using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DdoddoPDF.Core;

public enum UpdateStatus
{
    UpToDate,
    NotAvailable,
    UpdateAvailable
}

public sealed record UpdateCheckResult(
    UpdateStatus Status,
    string? LatestVersion = null,
    string? ReleaseUrl = null,
    string? ReleaseNotes = null);

/// <summary>Checks GitHub Releases and contains the offline-testable release parsing rules.</summary>
public static class UpdateChecker
{
    private const string RepositoryPath = "/ddoddocompany/DdoddoPDF";
    private static readonly Uri RepositoryUri = new(AppInfo.RepositoryUrl);

    public static int CompareVersions(string current, string latest)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(latest);

        var a = ParseVersion(current);
        var b = ParseVersion(latest);
        int core = a.Major.CompareTo(b.Major);
        if (core == 0) core = a.Minor.CompareTo(b.Minor);
        if (core == 0) core = a.Patch.CompareTo(b.Patch);
        if (core != 0) return core;

        // A stable version sorts after a prerelease with the same numeric part.
        if (a.Prerelease is null) return b.Prerelease is null ? 0 : 1;
        if (b.Prerelease is null) return -1;
        return ComparePrerelease(a.Prerelease, b.Prerelease);
    }

    public static UpdateCheckResult ParseReleaseJson(string json, string currentVersion)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(currentVersion);

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!TryGetString(root, "tag_name", out var tag) || !IsVersion(tag) ||
                !TryGetString(root, "html_url", out var releaseUrl) || !IsAllowedReleaseUrl(releaseUrl))
                return new(UpdateStatus.NotAvailable);

            TryGetString(root, "body", out var notes);
            var status = CompareVersions(currentVersion, tag) < 0
                ? UpdateStatus.UpdateAvailable
                : UpdateStatus.UpToDate;
            return new(status, tag, releaseUrl, notes);
        }
        catch (JsonException)
        {
            return new(UpdateStatus.NotAvailable);
        }
        catch (FormatException)
        {
            return new(UpdateStatus.NotAvailable);
        }
    }

    /// <summary>Allows only HTTPS links on this product's GitHub repository page.</summary>
    public static bool IsAllowedReleaseUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)) return false;

        var path = uri.AbsolutePath.TrimEnd('/');
        return path.Equals(RepositoryPath, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(RepositoryPath + "/", StringComparison.OrdinalIgnoreCase);
    }

    public static string ExtractChangelogSection(string? releaseNotes)
    {
        if (string.IsNullOrWhiteSpace(releaseNotes)) return string.Empty;
        var normalized = releaseNotes.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        int start = Array.FindIndex(lines, line => IsChangelogHeading(line));
        if (start < 0) return string.Empty;

        int end = lines.Length;
        for (int i = start + 1; i < lines.Length; i++)
        {
            if (IsHeading(lines[i])) { end = i; break; }
        }
        return string.Join('\n', lines[(start + 1)..end]).Trim();
    }

    public static async Task<UpdateCheckResult> CheckLatestAsync(
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        bool ownsClient = httpClient is null;
        httpClient ??= new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, BuildLatestApiUri());
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("DdoddoPDF", AppInfo.GetDisplayVersion()));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound || !response.IsSuccessStatusCode)
                return new(UpdateStatus.NotAvailable);

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseReleaseJson(json, AppInfo.GetDisplayVersion());
        }
        catch (HttpRequestException)
        {
            return new(UpdateStatus.NotAvailable);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(UpdateStatus.NotAvailable);
        }
        finally
        {
            if (ownsClient) httpClient.Dispose();
        }
    }

    private static Uri BuildLatestApiUri()
    {
        var segments = RepositoryUri.AbsolutePath.Trim('/').Split('/');
        return new Uri($"https://api.github.com/repos/{segments[0]}/{segments[1]}/releases/latest");
    }

    private static bool TryGetString(JsonElement root, string name, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String) return false;
        value = property.GetString() ?? string.Empty;
        return !string.IsNullOrWhiteSpace(value);
    }

    private static bool IsChangelogHeading(string line)
    {
        var heading = line.Trim();
        return heading.Equals("## 바뀐 점", StringComparison.OrdinalIgnoreCase) ||
               heading.Equals("## 변경 사항", StringComparison.OrdinalIgnoreCase) ||
               heading.Equals("## What's Changed", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHeading(string line) => line.TrimStart().StartsWith('#');

    private static bool IsVersion(string value)
    {
        try { _ = ParseVersion(value); return true; }
        catch (FormatException) { return false; }
    }

    private static (int Major, int Minor, int Patch, string? Prerelease) ParseVersion(string value)
    {
        var text = value.Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text[1..];
        int plus = text.IndexOf('+');
        if (plus >= 0) text = text[..plus];
        string? prerelease = null;
        int dash = text.IndexOf('-');
        if (dash >= 0) { prerelease = text[(dash + 1)..]; text = text[..dash]; }

        var parts = text.Split('.');
        if (parts.Length is < 1 or > 3 || parts.Any(p => p.Length == 0 || !p.All(char.IsAsciiDigit)) ||
            (prerelease is not null && (prerelease.Length == 0 || prerelease.Split('.').Any(p => p.Length == 0 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))))
            throw new FormatException("Invalid version.");
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
            (parts.Length > 1 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _)) ||
            (parts.Length > 2 && !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out _)))
            throw new FormatException("Invalid version.");
        int minor = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
        int patch = parts.Length > 2 ? int.Parse(parts[2], CultureInfo.InvariantCulture) : 0;
        return (major, minor, patch, prerelease);
    }

    private static int ComparePrerelease(string a, string b)
    {
        var left = a.Split('.');
        var right = b.Split('.');
        for (int i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            bool leftNumber = uint.TryParse(left[i], out uint leftValue);
            bool rightNumber = uint.TryParse(right[i], out uint rightValue);
            int part = leftNumber && rightNumber ? leftValue.CompareTo(rightValue)
                : leftNumber ? -1
                : rightNumber ? 1
                : string.Compare(left[i], right[i], StringComparison.Ordinal);
            if (part != 0) return part;
        }
        return left.Length.CompareTo(right.Length);
    }
}

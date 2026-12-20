using System.Reflection;

namespace DdoddoPDF.Core;

/// <summary>Shared product metadata and support links.</summary>
public static class AppInfo
{
    public const string ProductName = "또또PDF리더";
    public const string Tagline = "광고 없이 가볍고 빠른 PDF 뷰어";
    public const string RepositoryUrl = "https://github.com/ddoddocompany/DdoddoPDF";
    public const string ShareUrl = "https://github.com/ddoddocompany/DdoddoPDF/releases/latest";
    public const string AuthorPageUrl = "https://github.com/dukdo2";
    public const string GitHubSponsorsUrl = "https://github.com/sponsors/dukdo2";
    public const string ReportMail = "dukdo123@naver.com";

    public static string GetDisplayVersion()
    {
        var assembly = typeof(AppInfo).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(version))
            version = assembly.GetName().Version?.ToString();

        if (string.IsNullOrWhiteSpace(version))
            return "0.0.0";

        var metadataSeparator = version.IndexOf('+');
        return metadataSeparator >= 0 ? version[..metadataSeparator] : version;
    }

    public static string BuildReportMailto(string version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var subject = $"[{ProductName} {version}] 문제 신고";
        return $"mailto:{ReportMail}?subject={Uri.EscapeDataString(subject)}";
    }
}

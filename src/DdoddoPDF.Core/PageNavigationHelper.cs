namespace DdoddoPDF.Core;

/// <summary>Provides page rotation calculations and validation for links opened outside the application.</summary>
public static class PageNavigationHelper
{
    /// <summary>Normalizes any angle to the nearest supported right-angle rotation (0, 90, 180, or 270).</summary>
    public static int NormalizeRotation(int degrees)
    {
        var normalized = ((degrees % 360) + 360) % 360;
        return (int)(Math.Round(normalized / 90.0, MidpointRounding.AwayFromZero) % 4) * 90;
    }

    /// <summary>Advances the rotation by 90 degrees clockwise.</summary>
    public static int RotateClockwise(int currentDegrees) => (NormalizeRotation(currentDegrees) + 90) % 360;

    /// <summary>Advances the rotation by 90 degrees counterclockwise.</summary>
    public static int RotateCounterClockwise(int currentDegrees) => (NormalizeRotation(currentDegrees) + 270) % 360;

    /// <summary>Returns the displayed page dimensions after rotation.</summary>
    public static (double Width, double Height) GetRotatedSize(double width, double height, int degrees)
        => NormalizeRotation(degrees) is 90 or 270 ? (height, width) : (width, height);

    /// <summary>Accepts only absolute HTTP, HTTPS, and mailto links suitable for external navigation.</summary>
    public static bool TryValidateExternalUri(string? rawUri, out Uri? safeUri)
    {
        safeUri = null;
        if (string.IsNullOrWhiteSpace(rawUri) || rawUri.Any(char.IsControl) || !Uri.TryCreate(rawUri.Trim(), UriKind.Absolute, out var parsed))
            return false;

        if (parsed.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(parsed.Host))
                return false;
        }
        else if (!parsed.Scheme.Equals(Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase)
                 || string.IsNullOrWhiteSpace(parsed.OriginalString[(parsed.OriginalString.IndexOf(':') + 1)..]))
        {
            return false;
        }

        safeUri = parsed;
        return true;
    }
}


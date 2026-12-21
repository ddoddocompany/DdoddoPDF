using System.Globalization;

namespace DdoddoPDF.Core;

/// <summary>WCAG 2.x contrast between two hex colors (#RRGGBB or #AARRGGBB).</summary>
public static class ColorContrast
{
    /// <summary>
    /// Contrast ratio from 1 to 21. A translucent <paramref name="background"/> is first laid over
    /// <paramref name="under"/>, and a translucent foreground over the resulting background.
    /// </summary>
    public static double Ratio(string foreground, string background, string under = "#FFFFFF")
    {
        var back = Over(Parse(background), Parse(under));
        var front = Over(Parse(foreground), back);
        double a = Luminance(front), b = Luminance(back);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static (double A, double R, double G, double B) Parse(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        string s = hex.StartsWith('#') ? hex[1..] : hex;
        if (s.Length == 6) s = "FF" + s;
        if (s.Length != 8 || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
            throw new FormatException($"Not a hex color: {hex}");
        return ((v >> 24) / 255.0, (v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
    }

    private static (double A, double R, double G, double B) Over(
        (double A, double R, double G, double B) top, (double A, double R, double G, double B) bottom)
        => (1, top.R * top.A + bottom.R * (1 - top.A), top.G * top.A + bottom.G * (1 - top.A), top.B * top.A + bottom.B * (1 - top.A));

    private static double Luminance((double A, double R, double G, double B) c)
    {
        static double Channel(double value)
        {
            double s = value / 255;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
}

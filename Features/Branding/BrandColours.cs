using System.Globalization;

namespace Hub.Features.Branding;

/// <summary>WCAG 2.x contrast maths used to derive document header text from a tenant's primary colour.</summary>
public static class BrandColours
{
    public const string White = "#FFFFFF";
    public const string Black = "#000000";
    public const string DefaultTextLight = "#0D0C2C";
    private const double MinimumContrast = 4.5;

    /// <summary>WCAG contrast ratio (1 to 21) between two #RRGGBB colours.</summary>
    public static double Contrast(string first, string second)
    {
        var a = RelativeLuminance(first);
        var b = RelativeLuminance(second);
        var (lighter, darker) = a >= b ? (a, b) : (b, a);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>
    /// White or the light-theme text colour, whichever reads better on <paramref name="primary"/>; when neither reaches
    /// 4.5:1, white or black, whichever reads better. Returned upper-case.
    /// </summary>
    public static string PickHeaderText(string primary, string? textLight)
    {
        var candidate = (textLight ?? DefaultTextLight).ToUpperInvariant();
        var best = Contrast(primary, White) >= Contrast(primary, candidate) ? White : candidate;
        if (Contrast(primary, best) >= MinimumContrast) return best;

        return Contrast(primary, White) >= Contrast(primary, Black) ? White : Black;
    }

    private static double RelativeLuminance(string hex)
    {
        double Channel(int start)
        {
            var c = int.Parse(hex.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }
}

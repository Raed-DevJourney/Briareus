namespace Briareus.Tools.ColorStudio;

/// <summary>Describes the relationships available for generating a palette from one color.</summary>
public enum ColorHarmony
{
    /// <summary>The base hue and its opposite.</summary>
    Complementary,

    /// <summary>The base hue and its two adjacent hues.</summary>
    Analogous,

    /// <summary>Three hues 120 degrees apart.</summary>
    Triadic,

    /// <summary>Four hues 90 degrees apart.</summary>
    Tetradic,

    /// <summary>The base hue and the two neighbors of its opposite.</summary>
    SplitComplementary,

    /// <summary>The base hue along with a tint, tone, and shade.</summary>
    Monochromatic
}

/// <summary>Describes the neutral color to blend with the base color.</summary>
public enum ColorVariation
{
    /// <summary>Mixes with white to lighten the color.</summary>
    Tints,

    /// <summary>Mixes with black to darken the color.</summary>
    Shades,

    /// <summary>Mixes with middle gray to soften the color.</summary>
    Tones
}

/// <summary>Builds color relationships, CSS gradients, and text contrast measurements.</summary>
public static class ColorAnalysis
{
    private static readonly SrgbColor White = new(255, 255, 255);
    private static readonly SrgbColor Gray = new(128, 128, 128);
    private static readonly SrgbColor Black = new(0, 0, 0);

    /// <summary>Returns a harmony with the exact base color as its first item.</summary>
    public static IReadOnlyList<SrgbColor> CreateHarmony(SrgbColor color, ColorHarmony harmony)
    {
        if (harmony == ColorHarmony.Monochromatic)
        {
            return [color, Mix(color, White, 0.35), Mix(color, Gray, 0.35), Mix(color, Black, 0.45)];
        }

        ReadOnlySpan<int> offsets = harmony switch
        {
            ColorHarmony.Complementary => [180],
            ColorHarmony.Analogous => [-30, 30],
            ColorHarmony.Triadic => [120, 240],
            ColorHarmony.Tetradic => [90, 180, 270],
            ColorHarmony.SplitComplementary => [150, 210],
            _ => throw new ArgumentOutOfRangeException(nameof(harmony))
        };
        var (hue, saturation, lightness) = color.ToHsl();
        var palette = new SrgbColor[offsets.Length + 1];
        palette[0] = color;
        for (var index = 0; index < offsets.Length; index++)
        {
            palette[index + 1] = SrgbColor.FromHsl(hue + offsets[index], saturation, lightness);
        }

        return palette;
    }

    /// <summary>Returns five swatches in 20 percent blend increments through the neutral endpoint.</summary>
    public static IReadOnlyList<SrgbColor> CreateVariations(SrgbColor color, ColorVariation variation)
    {
        var neutral = variation switch
        {
            ColorVariation.Tints => White,
            ColorVariation.Shades => Black,
            ColorVariation.Tones => Gray,
            _ => throw new ArgumentOutOfRangeException(nameof(variation))
        };
        return [Mix(color, neutral, 0.2), Mix(color, neutral, 0.4), Mix(color, neutral, 0.6), Mix(color, neutral, 0.8), neutral];
    }

    /// <summary>Returns the WCAG contrast ratio for two opaque sRGB colors, from 1 to 21.</summary>
    public static double ContrastRatio(SrgbColor first, SrgbColor second)
    {
        var firstLuminance = RelativeLuminance(first);
        var secondLuminance = RelativeLuminance(second);
        return (Math.Max(firstLuminance, secondLuminance) + 0.05) / (Math.Min(firstLuminance, secondLuminance) + 0.05);
    }

    /// <summary>Interpolates in encoded sRGB, from the start color at 0 to the end color at 1.</summary>
    public static SrgbColor Mix(SrgbColor start, SrgbColor end, double amount)
    {
        SrgbColor.CheckUnit(amount, nameof(amount));
        return new(BlendChannel(start.Red, end.Red, amount), BlendChannel(start.Green, end.Green, amount),
            BlendChannel(start.Blue, end.Blue, amount));
    }

    /// <summary>Returns a two-stop CSS linear gradient at the given clockwise angle from up.</summary>
    public static string ToCssGradient(SrgbColor start, SrgbColor end, double degrees) =>
        FormattableString.Invariant($"linear-gradient({SrgbColor.NormalizeHue(degrees):0.##}deg, {start.ToHex()}, {end.ToHex()})");

    /// <summary>Gets relative luminance according to the WCAG sRGB definition.</summary>
    private static double RelativeLuminance(SrgbColor color) =>
        0.2126 * SrgbColor.ToLinear(color.Red) + 0.7152 * SrgbColor.ToLinear(color.Green) + 0.0722 * SrgbColor.ToLinear(color.Blue);

    /// <summary>Interpolates and rounds two encoded channels.</summary>
    private static byte BlendChannel(byte start, byte end, double amount) =>
        (byte)Math.Round(start + (end - start) * amount, MidpointRounding.AwayFromZero);
}

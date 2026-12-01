using Briareus.Tools.ColorStudio;
using Xunit;

namespace Briareus.Tests;

/// <summary>Tests color calculations and local palette discovery.</summary>
public sealed class ColorStudioTests
{
    /// <summary>Accepts short hex, named colors, common CSS values, and plain numeric notation.</summary>
    [Theory]
    [InlineData("#3af", "#33AAFF")]
    [InlineData(" 83d8c8 ", "#83D8C8")]
    [InlineData("rebeccapurple", "#663399")]
    [InlineData("darkslategrey", "#2F4F4F")]
    [InlineData("rgb 166 83 0", "#A65300")]
    [InlineData("RGB(50%, 0%, 100%)", "#8000FF")]
    [InlineData("rgb(30 60 90)", "#1E3C5A")]
    [InlineData("rgba(255, 0, 0, 1)", "#FF0000")]
    [InlineData("rgb(30, 60, 90, 100%)", "#1E3C5A")]
    [InlineData("RGBA(30 60 90 / 100%)", "#1E3C5A")]
    [InlineData("rgb(30 60 90/1)", "#1E3C5A")]
    [InlineData("hsl(-120deg, 100%, 50%)", "#0000FF")]
    [InlineData("hsl(.5turn 100% 50%)", "#00FFFF")]
    [InlineData("hsl(200grad 100 50)", "#00FFFF")]
    [InlineData("hsla(0, 100%, 50%, 100%)", "#FF0000")]
    [InlineData("hsl(120, 100%, 50%, 1)", "#00FF00")]
    [InlineData("hsla(120 100% 50%)", "#00FF00")]
    [InlineData("hsl(240 100% 50% / 1)", "#0000FF")]
    [InlineData("hsv 60 100 100", "#FFFF00")]
    [InlineData("oklch(0.62796 0.25768 29.234)", "#FF0000")]
    [InlineData("cmyk(0% 100% 100% 0%)", "#FF0000")]
    [InlineData("device-cmyk(0 1 1 0)", "#FF0000")]
    public void ParsesSupportedOpaqueValues(string input, string hex)
    {
        Assert.True(SrgbColor.TryParse(input, out var result));
        Assert.Equal(hex, result.ToHex());
    }

    /// <summary>Rejects incomplete values, out-of-range channels, and transparency.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#abcd")]
    [InlineData("#01020304")]
    [InlineData("transparent")]
    [InlineData("WindowText")]
    [InlineData("rgb(256, 0, 0)")]
    [InlineData("rgb(NaN, 0, 0)")]
    [InlineData("rgb(1,,2,3)")]
    [InlineData("rgb(1 2 3 / 50%)")]
    [InlineData("rgba(1, 2, 3, .5)")]
    [InlineData("rgb(1 2 3 1)")]
    [InlineData("rgb(1, 2, 3 / 1)")]
    [InlineData("rgba(1 2 3 / 1 / 1)")]
    [InlineData("rgb(1 2 3")]
    [InlineData("hsl(40 101% 50%)")]
    [InlineData("hsla(240 100% 50% / 0.5)")]
    [InlineData("hsl(240, 100%, 50%, 101%)")]
    [InlineData("oklch(.6 .4 120)")]
    public void RejectsUnsupportedValues(string? input) => Assert.False(SrgbColor.TryParse(input, out _));

    /// <summary>Uses the fixed sRGB endpoints, including the zero-ink CMYK case for white.</summary>
    [Fact]
    public void FormatsCanonicalValues()
    {
        var red = new SrgbColor(255, 0, 0);
        Assert.Equal("rgb(255, 0, 0)", red.ToCssRgb());
        Assert.Equal("hsl(0, 100%, 50%)", red.ToCssHsl());
        Assert.Equal("oklch(0.62796 0.25768 29.234)", red.ToCssOklch());
        Assert.Equal("cmyk(0% 100% 100% 0%)", red.ToCmyk());
        Assert.Equal("cmyk(0% 0% 0% 0%)", new SrgbColor(255, 255, 255).ToCmyk());
        Assert.Equal("cmyk(0% 0% 0% 100%)", new SrgbColor(0, 0, 0).ToCmyk());
    }

    /// <summary>Preserves sRGB swatches through the picker and the displayed color codes.</summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(128, 128, 128)]
    [InlineData(1, 244, 17)]
    [InlineData(255, 255, 0)]
    [InlineData(0, 0, 255)]
    [InlineData(131, 216, 200)]
    public void RoundTripsEncodedAndPickerColors(byte red, byte green, byte blue)
    {
        var color = new SrgbColor(red, green, blue);
        var (hue, saturation, value) = color.ToHsv();
        Assert.Equal(color, SrgbColor.FromHsv(hue, saturation, value));
        foreach (var representation in new[] { color.ToCssRgb(), color.ToCssHsl(), color.ToCssOklch(), color.ToCmyk() })
        {
            Assert.True(SrgbColor.TryParse(representation, out var parsed), representation);
            Assert.Equal(color, parsed);
        }
    }

    /// <summary>Places companion swatches at the expected positions on the RGB color wheel.</summary>
    [Theory]
    [InlineData(ColorHarmony.Complementary, "#FF0000,#00FFFF")]
    [InlineData(ColorHarmony.Analogous, "#FF0000,#FF0080,#FF8000")]
    [InlineData(ColorHarmony.Triadic, "#FF0000,#00FF00,#0000FF")]
    [InlineData(ColorHarmony.Tetradic, "#FF0000,#80FF00,#00FFFF,#8000FF")]
    [InlineData(ColorHarmony.SplitComplementary, "#FF0000,#00FF80,#0080FF")]
    public void CreatesExpectedHarmony(ColorHarmony harmony, string expected)
    {
        var generated = ColorAnalysis.CreateHarmony(new(255, 0, 0), harmony);
        Assert.Equal(expected, string.Join(',', generated.Select(color => color.ToHex())));
    }

    /// <summary>Blends five variations from the base color to the selected neutral.</summary>
    [Theory]
    [InlineData(ColorVariation.Tints, "#FF3333", "#FFFFFF")]
    [InlineData(ColorVariation.Shades, "#CC0000", "#000000")]
    [InlineData(ColorVariation.Tones, "#E61A1A", "#808080")]
    public void CreatesTonalVariations(ColorVariation variation, string first, string last)
    {
        var generated = ColorAnalysis.CreateVariations(new(255, 0, 0), variation);
        Assert.Equal(5, generated.Count);
        Assert.Equal(first, generated[0].ToHex());
        Assert.Equal(last, generated[^1].ToHex());
    }

    /// <summary>Uses unrounded WCAG ratios around the AA threshold.</summary>
    [Fact]
    public void CalculatesWcagTextContrast()
    {
        var white = new SrgbColor(255, 255, 255);
        var darkGray = new SrgbColor(118, 118, 118);
        var lightGray = new SrgbColor(119, 119, 119);
        Assert.Equal(21, ColorAnalysis.ContrastRatio(new(0, 0, 0), white), 8);
        Assert.Equal(1, ColorAnalysis.ContrastRatio(white, white));
        Assert.Equal(ColorAnalysis.ContrastRatio(white, darkGray), ColorAnalysis.ContrastRatio(darkGray, white));
        Assert.InRange(ColorAnalysis.ContrastRatio(darkGray, white), 4.54, 4.55);
        Assert.InRange(ColorAnalysis.ContrastRatio(lightGray, white), 4.47, 4.49);
    }

    /// <summary>Matches the CSS gradient direction and keeps encoded sRGB blend endpoints exact.</summary>
    [Fact]
    public void CreatesGradientAndMixesTwoColors()
    {
        var red = new SrgbColor(255, 0, 0);
        var blue = new SrgbColor(0, 0, 255);
        Assert.Equal(red, ColorAnalysis.Mix(red, blue, 0));
        Assert.Equal(blue, ColorAnalysis.Mix(red, blue, 1));
        Assert.Equal(new SrgbColor(128, 0, 128), ColorAnalysis.Mix(red, blue, 0.5));
        Assert.Equal("linear-gradient(90deg, #FF0000, #0000FF)", ColorAnalysis.ToCssGradient(red, blue, 450));
    }

    /// <summary>Filters the local palette catalog and shuffles to another palette in that theme.</summary>
    [Fact]
    public void FiltersAndExportsAnOfflinePalette()
    {
        var current = ColorPalettes.PickRandom(theme: PaletteTheme.Pastel);
        var next = ColorPalettes.PickRandom(current, PaletteTheme.Pastel);
        Assert.NotSame(current, next);
        Assert.Equal(PaletteTheme.Pastel, next.Theme);
        Assert.Equal(4, next.Colors.Count);
        Assert.Contains($"--palette-1: {next.Colors[0].ToHex()};", next.ToCssVariables());
        Assert.Contains($"--palette-4: {next.Colors[3].ToHex()};", next.ToCssVariables());
    }
}

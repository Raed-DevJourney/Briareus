namespace Briareus.Tools.ColorStudio;

/// <summary>Groups the built-in palettes by their predominant character.</summary>
public enum PaletteTheme
{
    /// <summary>Includes palettes from every theme.</summary>
    All,

    /// <summary>Includes palettes built around warm colors.</summary>
    Warm,

    /// <summary>Includes palettes built around cool colors.</summary>
    Cool,

    /// <summary>Includes light, soft palettes.</summary>
    Pastel,

    /// <summary>Includes muted palettes drawn from natural materials.</summary>
    Earthy,

    /// <summary>Includes palettes with bold accents.</summary>
    Vibrant
}

/// <summary>Represents a named, read-only four-color palette.</summary>
public sealed class ColorPalette
{
    /// <summary>Creates a palette from four locally defined swatches.</summary>
    internal ColorPalette(string name, PaletteTheme theme, params SrgbColor[] colors)
    {
        Name = name;
        Theme = theme;
        Colors = Array.AsReadOnly(colors);
    }

    /// <summary>Gets the palette's display name.</summary>
    public string Name { get; }

    /// <summary>Gets the group used to filter this palette.</summary>
    public PaletteTheme Theme { get; }

    /// <summary>Gets the palette's four swatches in display order.</summary>
    public IReadOnlyList<SrgbColor> Colors { get; }

    /// <summary>Writes the palette as a CSS custom properties block.</summary>
    public string ToCssVariables()
    {
        var declarations = Colors.Select((color, index) => FormattableString.Invariant($"  --palette-{index + 1}: {color.ToHex()};"));
        return string.Join(Environment.NewLine, declarations.Prepend(":root {").Append("}"));
    }
}

/// <summary>Provides original palette ideas that can be explored offline.</summary>
public static class ColorPalettes
{
    /// <summary>Gets the full catalog of locally authored palettes.</summary>
    public static IReadOnlyList<ColorPalette> All { get; } = Array.AsReadOnly<ColorPalette>(
    [
        Create("Cinnamon Dusk", PaletteTheme.Warm, 0xF8DCB2, 0xED9B71, 0xB95045, 0x59313B),
        Create("Saffron Market", PaletteTheme.Warm, 0xF6E7B1, 0xEEBB4D, 0xD77C43, 0x6E3A42),
        Create("Rosewood Studio", PaletteTheme.Warm, 0xF4D9C6, 0xD3A08C, 0xA95E62, 0x613747),
        Create("Icebound", PaletteTheme.Cool, 0xD5F2F4, 0x82CADC, 0x4B73A2, 0x252D4A),
        Create("Tidal Glass", PaletteTheme.Cool, 0xDCECE5, 0x83C5BE, 0x417B84, 0x283C54),
        Create("Blue Hour", PaletteTheme.Cool, 0xE0E3F2, 0xA6ACD8, 0x6977A7, 0x2E375F),
        Create("Lavender Mews", PaletteTheme.Pastel, 0xF5E1DC, 0xDCCBED, 0xBDDDEA, 0xC9E6D8),
        Create("Sunday Sorbet", PaletteTheme.Pastel, 0xFCEDD2, 0xF7CDD9, 0xD9D3F3, 0xCBE3CC),
        Create("Seafoam Paper", PaletteTheme.Pastel, 0xF5F0DB, 0xD1E6DC, 0xC2D9EB, 0xE2CEE8),
        Create("Terrace Garden", PaletteTheme.Earthy, 0xE5D7C0, 0xBD9977, 0x797E59, 0x464936),
        Create("Riverstone Clay", PaletteTheme.Earthy, 0xEDE6D5, 0xBD987D, 0x9C5F54, 0x595655),
        Create("Moss and Bark", PaletteTheme.Earthy, 0xE7DCAD, 0xA8AE76, 0x687458, 0x4C4035),
        Create("Arcade Signal", PaletteTheme.Vibrant, 0xFFD166, 0xEF5F7A, 0x675BDB, 0x1C2450),
        Create("Electric Orchard", PaletteTheme.Vibrant, 0xF6DC45, 0x43B97D, 0x119DAA, 0x393A92),
        Create("Lantern Festival", PaletteTheme.Vibrant, 0xFFBC6D, 0xE94E62, 0xA74098, 0x423277)
    ]);

    /// <summary>Picks a palette in the selected theme and skips the current palette when possible.</summary>
    public static ColorPalette PickRandom(ColorPalette? previous = null, PaletteTheme theme = PaletteTheme.All)
    {
        if (!Enum.IsDefined(theme))
        {
            throw new ArgumentOutOfRangeException(nameof(theme));
        }

        var candidates = All.Where(palette => (theme == PaletteTheme.All || palette.Theme == theme) && palette != previous).ToArray();
        return candidates.Length == 0
            ? previous ?? throw new InvalidOperationException("The selected palette theme is empty.")
            : candidates[Random.Shared.Next(candidates.Length)];
    }

    /// <summary>Creates a palette from four packed sRGB values.</summary>
    private static ColorPalette Create(string name, PaletteTheme theme, params uint[] values) =>
        new(name, theme, values.Select(value => new SrgbColor((byte)(value >> 16), (byte)((value >> 8) & 0xFF),
            (byte)(value & 0xFF))).ToArray());
}

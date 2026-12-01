namespace Briareus.Tools.ColorStudio;

/// <summary>Represents an opaque, eight-bit sRGB color.</summary>
/// <param name="Red">The red channel from 0 to 255.</param>
/// <param name="Green">The green channel from 0 to 255.</param>
/// <param name="Blue">The blue channel from 0 to 255.</param>
public readonly record struct SrgbColor(byte Red, byte Green, byte Blue)
{
    /// <summary>Reads an opaque color in one of the supported color notations.</summary>
    public static bool TryParse(string? text, out SrgbColor color) => ColorInput.TryParse(text, out color);

    /// <summary>Returns the six-digit CSS hexadecimal value.</summary>
    public string ToHex() => $"#{Red:X2}{Green:X2}{Blue:X2}";

    /// <summary>Returns the CSS <c>rgb()</c> value.</summary>
    public string ToCssRgb() => FormattableString.Invariant($"rgb({Red}, {Green}, {Blue})");

    /// <summary>Returns the CSS <c>hsl()</c> value, with saturation and lightness as percentages.</summary>
    public string ToCssHsl()
    {
        var (hue, saturation, lightness) = ToHsl();
        return FormattableString.Invariant($"hsl({hue:0.##}, {saturation * 100:0.##}%, {lightness * 100:0.##}%)");
    }

    /// <summary>Returns the CSS <c>oklch()</c> value in D65-relative OKLCH.</summary>
    public string ToCssOklch()
    {
        var (lightness, chroma, hue) = ToOklch();
        return FormattableString.Invariant($"oklch({lightness:0.#####} {chroma:0.#####} {hue:0.###})");
    }

    /// <summary>Returns an unprofiled CMYK approximation expressed in percentages.</summary>
    public string ToCmyk()
    {
        var peak = Math.Max(Red, Math.Max(Green, Blue));
        if (peak == 0)
        {
            return "cmyk(0% 0% 0% 100%)";
        }

        var cyan = (peak - Red) * 100.0 / peak;
        var magenta = (peak - Green) * 100.0 / peak;
        var yellow = (peak - Blue) * 100.0 / peak;
        var black = (255 - peak) * 100.0 / 255;
        return FormattableString.Invariant($"cmyk({cyan:0.##}% {magenta:0.##}% {yellow:0.##}% {black:0.##}%)");
    }

    /// <summary>Returns hue in degrees and saturation and value as fractions from 0 to 1.</summary>
    public (double Hue, double Saturation, double Value) ToHsv()
    {
        var (hue, minimum, maximum) = GetChannelRange();
        return (hue, maximum == 0 ? 0 : (maximum - minimum) / maximum, maximum);
    }

    /// <summary>Returns hue in degrees and saturation and lightness as fractions from 0 to 1.</summary>
    public (double Hue, double Saturation, double Lightness) ToHsl()
    {
        var (hue, minimum, maximum) = GetChannelRange();
        var lightness = (minimum + maximum) / 2;
        var saturation = maximum == minimum ? 0 : (maximum - minimum) / (1 - Math.Abs(2 * lightness - 1));
        return (hue, Math.Clamp(saturation, 0, 1), lightness);
    }

    /// <summary>Creates an sRGB color from a hue in degrees and saturation and value fractions.</summary>
    public static SrgbColor FromHsv(double hue, double saturation, double value)
    {
        CheckUnit(saturation, nameof(saturation));
        CheckUnit(value, nameof(value));
        var chroma = value * saturation;
        return FromCylindrical(hue, chroma, value - chroma);
    }

    /// <summary>Creates an sRGB color from a hue in degrees and saturation and lightness fractions.</summary>
    public static SrgbColor FromHsl(double hue, double saturation, double lightness)
    {
        CheckUnit(saturation, nameof(saturation));
        CheckUnit(lightness, nameof(lightness));
        var chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        return FromCylindrical(hue, chroma, lightness - chroma / 2);
    }

    /// <summary>Creates an sRGB color when the OKLCH coordinates are inside the sRGB gamut.</summary>
    internal static bool TryFromOklch(double lightness, double chroma, double hue, out SrgbColor color)
    {
        var angle = hue * Math.PI / 180;
        var a = chroma * Math.Cos(angle);
        var b = chroma * Math.Sin(angle);
        var l = Cube(lightness + 0.3963377774 * a + 0.2158037573 * b);
        var m = Cube(lightness - 0.1055613458 * a - 0.0638541728 * b);
        var s = Cube(lightness - 0.0894841775 * a - 1.2914855480 * b);
        var red = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s;
        var green = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s;
        var blue = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;

        // Exported OKLCH decimals can fall just outside a gamut edge when read back.
        const double edgeTolerance = 0.0001;
        color = default;
        if (red is < -edgeTolerance or > 1 + edgeTolerance || green is < -edgeTolerance or > 1 + edgeTolerance ||
            blue is < -edgeTolerance or > 1 + edgeTolerance)
        {
            return false;
        }

        color = FromUnits(FromLinear(red), FromLinear(green), FromLinear(blue));
        return true;
    }

    /// <summary>Converts an sRGB channel to its linear-light value.</summary>
    internal static double ToLinear(byte channel)
    {
        var unit = channel / 255.0;
        return unit <= 0.04045 ? unit / 12.92 : Math.Pow((unit + 0.055) / 1.055, 2.4);
    }

    /// <summary>Reduces a finite angle to a degree value in [0, 360).</summary>
    internal static double NormalizeHue(double degrees)
    {
        if (!double.IsFinite(degrees))
        {
            throw new ArgumentOutOfRangeException(nameof(degrees), "An angle must be finite.");
        }

        var angle = degrees % 360;
        return angle == 0 ? 0 : angle < 0 ? (angle + 360) % 360 : angle;
    }

    /// <summary>Rounds an sRGB channel fraction to the nearest representable byte.</summary>
    internal static byte ToByte(double unit) => (byte)Math.Round(Math.Clamp(unit, 0, 1) * 255, MidpointRounding.AwayFromZero);

    /// <summary>Gets the shared cylindrical hue and encoded channel range.</summary>
    private (double Hue, double Minimum, double Maximum) GetChannelRange()
    {
        var minimum = Math.Min(Red, Math.Min(Green, Blue));
        var maximum = Math.Max(Red, Math.Max(Green, Blue));
        var range = maximum - minimum;
        if (range == 0)
        {
            return (0, minimum / 255.0, maximum / 255.0);
        }

        var step = maximum == Red ? (Green - Blue) / (double)range
            : maximum == Green ? 2 + (Blue - Red) / (double)range
            : 4 + (Red - Green) / (double)range;
        return (NormalizeHue(step * 60), minimum / 255.0, maximum / 255.0);
    }

    /// <summary>Converts linear sRGB through the OKLab matrices into polar OKLCH.</summary>
    private (double Lightness, double Chroma, double Hue) ToOklch()
    {
        var red = ToLinear(Red);
        var green = ToLinear(Green);
        var blue = ToLinear(Blue);
        var l = Math.Cbrt(0.4122214708 * red + 0.5363325363 * green + 0.0514459929 * blue);
        var m = Math.Cbrt(0.2119034982 * red + 0.6806995451 * green + 0.1073969566 * blue);
        var s = Math.Cbrt(0.0883024619 * red + 0.2817188376 * green + 0.6299787005 * blue);
        var lightness = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
        if (Red == Green && Green == Blue)
        {
            return (lightness, 0, 0);
        }

        var a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        var b = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        return (lightness, Math.Sqrt(a * a + b * b), NormalizeHue(Math.Atan2(b, a) * 180 / Math.PI));
    }

    /// <summary>Creates an sRGB color from a cylindrical hue, chroma and additive component.</summary>
    private static SrgbColor FromCylindrical(double hue, double chroma, double offset)
    {
        var sector = NormalizeHue(hue) / 60;
        var intermediate = chroma * (1 - Math.Abs(sector % 2 - 1));
        var (red, green, blue) = (int)sector switch
        {
            0 => (chroma, intermediate, 0d),
            1 => (intermediate, chroma, 0d),
            2 => (0d, chroma, intermediate),
            3 => (0d, intermediate, chroma),
            4 => (intermediate, 0d, chroma),
            _ => (chroma, 0d, intermediate)
        };
        return FromUnits(red + offset, green + offset, blue + offset);
    }

    /// <summary>Converts channel fractions to an eight-bit color.</summary>
    private static SrgbColor FromUnits(double red, double green, double blue) => new(ToByte(red), ToByte(green), ToByte(blue));

    /// <summary>Encodes a linear-light sRGB value with the sRGB transfer function.</summary>
    private static double FromLinear(double linear) => linear <= 0.0031308 ? linear * 12.92 : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;

    /// <summary>Raises a coordinate to the third power.</summary>
    private static double Cube(double value) => value * value * value;

    /// <summary>Requires a finite fractional value in [0, 1].</summary>
    internal static void CheckUnit(double value, string parameterName)
    {
        if (!(value >= 0 && value <= 1))
        {
            throw new ArgumentOutOfRangeException(parameterName, "Enter a fraction from 0 to 1.");
        }
    }
}

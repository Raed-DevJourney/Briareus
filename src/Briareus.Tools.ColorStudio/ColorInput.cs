using System.Drawing;
using System.Globalization;

namespace Briareus.Tools.ColorStudio;

/// <summary>Parses the bounded, opaque color notations used by the color workspace.</summary>
internal static class ColorInput
{
    private const int MaximumLength = 96;

    /// <summary>Parses hexadecimal, named, CSS, and simplified numeric colors.</summary>
    internal static bool TryParse(string? text, out SrgbColor color)
    {
        color = default;
        if (text is null || text.Length > MaximumLength)
        {
            return false;
        }

        text = text.Trim();
        if (text.Length == 0)
        {
            return false;
        }

        var hex = text.AsSpan(text[0] == '#' ? 1 : 0);
        if (TryHex(hex, out color))
        {
            return true;
        }

        var nameEnd = 0;
        while (nameEnd < text.Length && (char.IsAsciiLetter(text[nameEnd]) || text[nameEnd] == '-'))
        {
            nameEnd++;
        }

        if (nameEnd == text.Length)
        {
            return TryNamed(text, out color);
        }

        if (nameEnd == 0 || text[nameEnd] != '(' && !char.IsWhiteSpace(text[nameEnd]))
        {
            return false;
        }

        var name = text[..nameEnd].ToLowerInvariant();
        var arguments = text[nameEnd..].Trim();
        if (arguments.StartsWith('('))
        {
            if (!arguments.EndsWith(')'))
            {
                return false;
            }

            arguments = arguments[1..^1];
        }

        if (name is "rgb" or "rgba" or "hsl" or "hsla")
        {
            return TryRgbOrHsl(name, arguments, out color);
        }

        var components = SplitComponents(arguments);
        return name switch
        {
            "hsv" => TryCylindrical(name, components, out color),
            "oklch" => TryOklch(components, out color),
            "cmyk" or "device-cmyk" => TryCmyk(components, name == "device-cmyk", out color),
            _ => false
        };
    }

    /// <summary>Reads RGB or HSL aliases with optional fully opaque alpha in CSS notation.</summary>
    private static bool TryRgbOrHsl(string name, string arguments, out SrgbColor color)
    {
        color = default;
        var usesCommas = arguments.Contains(',');
        var alphaSeparator = arguments.IndexOf('/');
        if (alphaSeparator >= 0)
        {
            if (usesCommas || !IsOpaqueAlpha(arguments.AsSpan(alphaSeparator + 1).Trim()))
            {
                return false;
            }

            arguments = arguments[..alphaSeparator];
        }

        var components = SplitComponents(arguments);
        if (usesCommas && components.Length == 4 && IsOpaqueAlpha(components[3]))
        {
            components = components[..3];
        }

        return name is "rgb" or "rgba" ? TryRgb(components, out color) : TryCylindrical("hsl", components, out color);
    }

    /// <summary>Splits color channels on commas or on runs of whitespace.</summary>
    private static string[] SplitComponents(string arguments) => arguments.Contains(',')
        ? arguments.Split(',', StringSplitOptions.TrimEntries)
        : arguments.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Checks for an alpha component representing 100 percent opacity.</summary>
    private static bool IsOpaqueAlpha(ReadOnlySpan<char> text) => TryComponent(text, 1, out var alpha) && alpha == 1;

    /// <summary>Reads short and full hexadecimal values without an optional number prefix.</summary>
    private static bool TryHex(ReadOnlySpan<char> text, out SrgbColor color)
    {
        color = default;
        if (text.Length is not (3 or 6) || !uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        color = text.Length == 3
            ? new((byte)(17 * (value >> 8)), (byte)(17 * ((value >> 4) & 0xF)), (byte)(17 * (value & 0xF)))
            : new((byte)(value >> 16), (byte)((value >> 8) & 0xFF), (byte)(value & 0xFF));
        return true;
    }

    /// <summary>Reads a standard named color from the fixed platform palette.</summary>
    private static bool TryNamed(string text, out SrgbColor color)
    {
        if (string.Equals(text, "rebeccapurple", StringComparison.OrdinalIgnoreCase))
        {
            color = new(102, 51, 153);
            return true;
        }

        var named = Color.FromName(text.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));
        color = default;
        if (!named.IsKnownColor || named.IsSystemColor || named.A != 255)
        {
            return false;
        }

        color = new(named.R, named.G, named.B);
        return true;
    }

    /// <summary>Reads the three encoded RGB channels as bytes or percentages.</summary>
    private static bool TryRgb(string[] components, out SrgbColor color)
    {
        color = default;
        if (components.Length != 3 || !TryComponent(components[0], 255, out var red) ||
            !TryComponent(components[1], 255, out var green) || !TryComponent(components[2], 255, out var blue))
        {
            return false;
        }

        color = new((byte)Math.Round(red, MidpointRounding.AwayFromZero),
            (byte)Math.Round(green, MidpointRounding.AwayFromZero), (byte)Math.Round(blue, MidpointRounding.AwayFromZero));
        return true;
    }

    /// <summary>Reads HSL or HSV coordinates and converts them to encoded sRGB.</summary>
    private static bool TryCylindrical(string name, string[] components, out SrgbColor color)
    {
        color = default;
        if (components.Length != 3 || !TryHue(components[0], out var hue) ||
            !TryComponent(components[1], 100, out var saturation) || !TryComponent(components[2], 100, out var level))
        {
            return false;
        }

        color = name == "hsl" ? SrgbColor.FromHsl(hue, saturation / 100, level / 100)
            : SrgbColor.FromHsv(hue, saturation / 100, level / 100);
        return true;
    }

    /// <summary>Reads an OKLCH value and requires the result to be within the sRGB gamut.</summary>
    private static bool TryOklch(string[] components, out SrgbColor color)
    {
        color = default;
        return components.Length == 3 && TryComponent(components[0], 1, out var lightness) &&
            TryComponent(components[1], 0.4, out var chroma) && TryHue(components[2], out var hue) &&
            SrgbColor.TryFromOklch(lightness, chroma, hue, out color);
    }

    /// <summary>Reads CMYK percentages or CSS <c>device-cmyk()</c> component fractions.</summary>
    private static bool TryCmyk(string[] components, bool fractions, out SrgbColor color)
    {
        color = default;
        var maximum = fractions ? 1 : 100;
        if (components.Length != 4 || !TryComponent(components[0], maximum, out var cyan) ||
            !TryComponent(components[1], maximum, out var magenta) ||
            !TryComponent(components[2], maximum, out var yellow) ||
            !TryComponent(components[3], maximum, out var black))
        {
            return false;
        }

        var level = 1 - black / maximum;
        color = new(SrgbColor.ToByte((1 - cyan / maximum) * level), SrgbColor.ToByte((1 - magenta / maximum) * level),
            SrgbColor.ToByte((1 - yellow / maximum) * level));
        return true;
    }

    /// <summary>Reads one bounded numeric or percentage component using CSS decimal punctuation.</summary>
    private static bool TryComponent(ReadOnlySpan<char> text, double maximum, out double value)
    {
        var isPercent = text.EndsWith("%", StringComparison.Ordinal);
        var number = isPercent ? text[..^1] : text;
        value = 0;
        if (!TryNumber(number, out var parsed) || parsed < 0 || parsed > (isPercent ? 100 : maximum))
        {
            return false;
        }

        value = isPercent ? parsed * maximum / 100 : parsed;
        return true;
    }

    /// <summary>Reads a hue angle in degrees, grads, radians, turns or unitless degrees.</summary>
    private static bool TryHue(string text, out double hue)
    {
        ReadOnlySpan<char> number = text;
        var scale = 1.0;
        if (number.EndsWith("turn", StringComparison.OrdinalIgnoreCase))
        {
            number = number[..^4];
            scale = 360;
        }
        else if (number.EndsWith("grad", StringComparison.OrdinalIgnoreCase))
        {
            number = number[..^4];
            scale = 0.9;
        }
        else if (number.EndsWith("rad", StringComparison.OrdinalIgnoreCase))
        {
            number = number[..^3];
            scale = 180 / Math.PI;
        }
        else if (number.EndsWith("deg", StringComparison.OrdinalIgnoreCase))
        {
            number = number[..^3];
        }

        var success = TryNumber(number, out hue);
        hue *= scale;
        if (!success || !double.IsFinite(hue))
        {
            return false;
        }

        hue = SrgbColor.NormalizeHue(hue);
        return true;
    }

    /// <summary>Reads a finite, culture-independent value without embedded whitespace or thousands separators.</summary>
    private static bool TryNumber(ReadOnlySpan<char> text, out double number) =>
        double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
}

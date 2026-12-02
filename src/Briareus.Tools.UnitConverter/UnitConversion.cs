namespace Briareus.Tools.UnitConverter;

/// <summary>Represents a supported measurement and its scale relative to the other units in its category.</summary>
public sealed class UnitDefinition
{
    /// <summary>Initializes a unit's scale and reference point.</summary>
    internal UnitDefinition(string name, string symbol, UnitKind kind, decimal scaleNumerator,
        decimal scaleDenominator, decimal referencePoint, decimal? minimumValue)
    {
        Name = name;
        Symbol = symbol;
        Kind = kind;
        ScaleNumerator = scaleNumerator;
        ScaleDenominator = scaleDenominator;
        ReferencePoint = referencePoint;
        MinimumValue = minimumValue;
    }

    /// <summary>Gets the unit's unambiguous display name.</summary>
    public string Name { get; }

    /// <summary>Gets the symbol or short form used to report a measurement.</summary>
    public string Symbol { get; }

    /// <summary>Gets the name and short form used on a unit picker.</summary>
    public string DisplayName => $"{Name} ({Symbol})";

    /// <summary>Gets the common measurement dimension shared by compatible units.</summary>
    internal UnitKind Kind { get; }

    /// <summary>Gets the numerator of the conversion factor to the category's reference unit.</summary>
    internal decimal ScaleNumerator { get; }

    /// <summary>Gets the denominator of the conversion factor to the category's reference unit.</summary>
    internal decimal ScaleDenominator { get; }

    /// <summary>Gets the value in this unit that corresponds to zero on the reference scale.</summary>
    internal decimal ReferencePoint { get; }

    /// <summary>Gets the minimum physically possible value for an absolute temperature, when applicable.</summary>
    internal decimal? MinimumValue { get; }
}

/// <summary>Groups units that measure the same physical quantity.</summary>
public sealed class UnitCategory
{
    /// <summary>Initializes the category and its read-only ordered unit choices.</summary>
    internal UnitCategory(string name, params UnitDefinition[] units)
    {
        Name = name;
        Units = Array.AsReadOnly(units);
    }

    /// <summary>Gets the label displayed on the category picker.</summary>
    public string Name { get; }

    /// <summary>Gets the available units, with the default source and target listed first.</summary>
    public IReadOnlyList<UnitDefinition> Units { get; }
}

/// <summary>Identifies the mathematical dimension used to match compatible units.</summary>
internal enum UnitKind
{
    /// <summary>Units of mass.</summary>
    Mass,

    /// <summary>Units of length.</summary>
    Length,

    /// <summary>Absolute temperature scales.</summary>
    Temperature,

    /// <summary>Units of area.</summary>
    Area,

    /// <summary>Units of volume.</summary>
    Volume,

    /// <summary>Units of speed.</summary>
    Speed,

    /// <summary>Units of duration.</summary>
    Time,

    /// <summary>Decimal and binary units of data size.</summary>
    DataSize,

    /// <summary>Units of pressure.</summary>
    Pressure,

    /// <summary>Units of energy.</summary>
    Energy
}

/// <summary>Converts measurements locally with decimal arithmetic and a fixed unit catalog.</summary>
public static class UnitConversion
{
    private const string RangeError = "The converted value is outside the supported numeric range.";

    /// <summary>Shows every digit a decimal can hold: one integer placeholder and 28 optional decimal places.</summary>
    private const string ResultFormat = "0.############################";

    /// <summary>Gets the supported measurement categories in display order.</summary>
    public static IReadOnlyList<UnitCategory> Categories { get; } = UnitCatalog.CreateCategories();

    /// <summary>Converts a measurement between compatible units and reports invalid or out-of-range values.</summary>
    /// <param name="value">The measurement on the source scale.</param>
    /// <param name="from">The unit used by the input.</param>
    /// <param name="to">The unit desired for the result.</param>
    /// <param name="result">The converted value when successful.</param>
    /// <param name="error">An explanation when conversion fails.</param>
    /// <returns>Whether a converted value is available.</returns>
    public static bool TryConvert(decimal value, UnitDefinition from, UnitDefinition to, out decimal result, out string? error)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        result = 0;
        error = null;

        if (from.Kind != to.Kind)
        {
            error = "Choose two units from the same category.";
            return false;
        }

        if (from.MinimumValue is { } minimum && value < minimum)
        {
            error = "Temperature cannot be below absolute zero.";
            return false;
        }

        if (ReferenceEquals(from, to))
        {
            result = value;
            return true;
        }

        try
        {
            var numerator = from.ScaleNumerator * to.ScaleDenominator;
            var denominator = from.ScaleDenominator * to.ScaleNumerator;
            var centeredValue = value - from.ReferencePoint;
            var converted = ApplyScale(centeredValue, numerator, denominator) + to.ReferencePoint;
            if (converted == 0 && value != 0 && from.MinimumValue is null)
            {
                error = RangeError;
                return false;
            }

            result = converted;
            return true;
        }
        catch (OverflowException)
        {
            error = RangeError;
            return false;
        }
    }

    /// <summary>Formats a converted value for display and copying as a plain decimal, without trailing zeros.</summary>
    /// <param name="value">The converted measurement.</param>
    /// <param name="culture">The culture that supplies the decimal separator and the negative sign.</param>
    /// <returns>The value as text in the culture's number format, never in scientific notation.</returns>
    public static string FormatResult(decimal value, IFormatProvider culture) => value.ToString(ResultFormat, culture);

    /// <summary>Scales a decimal value while avoiding an overflowing intermediate product when possible.</summary>
    private static decimal ApplyScale(decimal value, decimal numerator, decimal denominator)
    {
        if (numerator == denominator)
        {
            return value;
        }

        // Lift fractional factors together so a representable final result is not rounded by an early underflow.
        while (numerator < 1 || denominator < 1)
        {
            numerator *= 10;
            denominator *= 10;
        }

        try
        {
            return value * numerator / denominator;
        }
        catch (OverflowException)
        {
            return value / denominator * numerator;
        }
    }
}

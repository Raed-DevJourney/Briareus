using System.Globalization;
using Briareus.Tools.UnitConverter;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies the unit catalog and decimal conversion calculations.</summary>
public sealed class UnitConversionTests
{
    /// <summary>Creates reference cases across every category, including absolute zero and different volume systems.</summary>
    public static TheoryData<string, string, string, decimal, decimal> ReferenceConversions() => new()
    {
        { "Weight", "lb", "kg", 1, 0.45359237m },
        { "Weight", "oz", "lb", 16, 1 },
        { "Distance", "in", "mm", 1, 25.4m },
        { "Distance", "mi", "km", 1, 1.609344m },
        { "Temperature", "°C", "°F", 0, 32 },
        { "Temperature", "°C", "°F", 100, 212 },
        { "Temperature", "°F", "°C", 212, 100 },
        { "Temperature", "°F", "°C", -40, -40 },
        { "Temperature", "°F", "K", -459.67m, 0 },
        { "Temperature", "K", "°F", 0, -459.67m },
        { "Temperature", "K", "°C", 273.15m, 0 },
        { "Area", "ac", "m²", 1, 4046.8564224m },
        { "Area", "ft²", "in²", 6e-27m, 8.64e-25m },
        { "Volume", "US gal", "L", 1, 3.785411784m },
        { "Volume", "imp gal", "L", 1, 4.54609m },
        { "Volume", "US tbsp", "US tsp", 2, 6 },
        { "Speed", "km/h", "m/s", 36, 10 },
        { "Speed", "kn", "km/h", 1, 1.852m },
        { "Time", "d", "h", 1, 24 },
        { "Time", "ms", "μs", 1, 1000 },
        { "Data Size", "MB", "B", 1, 1_000_000 },
        { "Data Size", "MiB", "B", 1, 1_048_576 },
        { "Data Size", "GiB", "bit", 1, 8_589_934_592 },
        { "Pressure", "atm", "Pa", 1, 101_325 },
        { "Pressure", "Torr", "atm", 760, 1 },
        { "Energy", "kWh", "MJ", 1, 3.6m },
        { "Energy", "kcal", "J", 1, 4184 }
    };

    /// <summary>Verifies exact results when the reference value is representable as a decimal.</summary>
    [Theory]
    [MemberData(nameof(ReferenceConversions))]
    public void Convert_MatchesReferenceValues(string category, string fromSymbol, string toSymbol, decimal input, decimal expected)
    {
        var from = FindUnit(category, fromSymbol);
        var to = FindUnit(category, toSymbol);

        Assert.True(UnitConversion.TryConvert(input, from, to, out var result, out var error), error);
        Assert.Null(error);
        Assert.Equal(expected, result);
    }

    /// <summary>Checks the physical minimum on different scales and when both selections are identical.</summary>
    [Theory]
    [InlineData("°C", "K", "-273.151")]
    [InlineData("°F", "°F", "-459.671")]
    [InlineData("K", "°C", "-0.001")]
    public void Convert_RejectsTemperaturesBelowAbsoluteZero(string fromSymbol, string toSymbol, string inputText)
    {
        var from = FindUnit("Temperature", fromSymbol);
        var to = FindUnit("Temperature", toSymbol);
        var input = decimal.Parse(inputText, System.Globalization.CultureInfo.InvariantCulture);

        Assert.False(UnitConversion.TryConvert(input, from, to, out _, out var error));
        Assert.Contains("absolute zero", error, StringComparison.Ordinal);
    }

    /// <summary>Prevents accidental conversion between different categories.</summary>
    [Fact]
    public void Convert_RejectsIncompatibleUnits()
    {
        Assert.False(UnitConversion.TryConvert(12, FindUnit("Weight", "kg"), FindUnit("Distance", "m"), out _, out var error));
        Assert.Contains("same category", error, StringComparison.Ordinal);
    }

    /// <summary>Reports extreme converted results that would overflow or round to zero.</summary>
    [Fact]
    public void Convert_ReportsNumericRange()
    {
        var metre = FindUnit("Distance", "m");
        var kilometre = FindUnit("Distance", "km");
        const decimal smallestPositiveDecimal = 0.0000000000000000000000000001m;

        Assert.False(UnitConversion.TryConvert(decimal.MaxValue, kilometre, metre, out _, out var overflow));
        Assert.Contains("numeric range", overflow, StringComparison.Ordinal);
        Assert.False(UnitConversion.TryConvert(smallestPositiveDecimal, metre, kilometre, out _, out var underflow));
        Assert.Contains("numeric range", underflow, StringComparison.Ordinal);
    }

    /// <summary>Allows values whose intermediate product is large but whose result still fits.</summary>
    [Fact]
    public void Convert_RecoversWhenOnlyIntermediateProductOverflows()
    {
        var kilobyte = FindUnit("Data Size", "kB");
        var megabyte = FindUnit("Data Size", "MB");
        Assert.True(UnitConversion.TryConvert(decimal.MaxValue, kilobyte, megabyte, out var result, out var error), error);
        Assert.Equal(decimal.MaxValue / 1000, result);
    }

    /// <summary>Checks the default unit choices exposed to the desktop editor.</summary>
    [Theory]
    [InlineData("Weight", "kg", "lb")]
    [InlineData("Distance", "m", "ft")]
    [InlineData("Temperature", "°C", "°F")]
    public void Catalog_OffersCompatibleDefaultUnits(string name, string fromSymbol, string toSymbol)
    {
        var category = Assert.Single(UnitConversion.Categories, category => category.Name == name);
        Assert.Equal(fromSymbol, category.Units[0].Symbol);
        Assert.Equal(toSymbol, category.Units[1].Symbol);
        Assert.Contains(fromSymbol, category.Units[0].DisplayName, StringComparison.Ordinal);
    }

    /// <summary>Shows results as plain decimals with the culture's separator, however small or precise they are.</summary>
    [Theory]
    [InlineData("0.0000254", "en-US", "0.0000254")]
    [InlineData("0.0000254", "de-DE", "0,0000254")]
    [InlineData("-0.000001", "en-US", "-0.000001")]
    [InlineData("0.000000000000000000000000864", "en-US", "0.000000000000000000000000864")]
    [InlineData("2.2046226218487758072297380135", "en-US", "2.2046226218487758072297380135")]
    [InlineData("1500.50", "en-US", "1500.5")]
    [InlineData("79228162514264337593543950335", "en-US", "79228162514264337593543950335")]
    public void FormatResult_UsesPlainDecimalNotation(string valueText, string cultureName, string expected)
    {
        var value = decimal.Parse(valueText, CultureInfo.InvariantCulture);

        Assert.Equal(expected, UnitConversion.FormatResult(value, CultureInfo.GetCultureInfo(cultureName)));
    }

    /// <summary>Returns the single unit matching a category and symbol in the catalog.</summary>
    private static UnitDefinition FindUnit(string categoryName, string symbol) =>
        Assert.Single(Assert.Single(UnitConversion.Categories, category => category.Name == categoryName).Units,
            unit => unit.Symbol == symbol);
}

namespace Briareus.Tools.UnitConverter;

/// <summary>Defines common SI, U.S. customary, imperial, and digital storage units.</summary>
internal static class UnitCatalog
{
    private const decimal MetresPerFoot = 0.3048m;
    private const decimal MetresPerInch = 0.0254m;
    private const decimal MetresPerMile = 1609.344m;
    private const decimal MetresPerNauticalMile = 1852m;
    private const decimal KilogramsPerPound = 0.45359237m;
    private const decimal LitresPerUsGallon = 3.785411784m;
    private const decimal LitresPerImperialGallon = 4.54609m;
    private const decimal SecondsPerHour = 3600m;
    private const decimal StandardGravity = 9.80665m;

    /// <summary>Builds the read-only catalog with the default source and target first in each category.</summary>
    internal static IReadOnlyList<UnitCategory> CreateCategories() => Array.AsReadOnly<UnitCategory>(
    [
        new("Weight",
            Unit(UnitKind.Mass, "Kilogram", "kg", 1),
            Unit(UnitKind.Mass, "Pound", "lb", KilogramsPerPound),
            Unit(UnitKind.Mass, "Milligram", "mg", 0.000001m),
            Unit(UnitKind.Mass, "Gram", "g", 0.001m),
            Unit(UnitKind.Mass, "Metric tonne", "t", 1000),
            Unit(UnitKind.Mass, "Ounce", "oz", KilogramsPerPound / 16),
            Unit(UnitKind.Mass, "Stone", "st", KilogramsPerPound * 14),
            Unit(UnitKind.Mass, "US short ton", "US ton", KilogramsPerPound * 2000),
            Unit(UnitKind.Mass, "Imperial long ton", "long ton", KilogramsPerPound * 2240)),

        new("Distance",
            Unit(UnitKind.Length, "Metre", "m", 1),
            Unit(UnitKind.Length, "Foot", "ft", MetresPerFoot),
            Unit(UnitKind.Length, "Millimetre", "mm", 0.001m),
            Unit(UnitKind.Length, "Centimetre", "cm", 0.01m),
            Unit(UnitKind.Length, "Kilometre", "km", 1000),
            Unit(UnitKind.Length, "Inch", "in", MetresPerInch),
            Unit(UnitKind.Length, "Yard", "yd", MetresPerFoot * 3),
            Unit(UnitKind.Length, "Mile", "mi", MetresPerMile),
            Unit(UnitKind.Length, "Nautical mile", "nmi", MetresPerNauticalMile)),

        new("Temperature",
            Unit(UnitKind.Temperature, "Degree Celsius", "°C", 1, minimumValue: -273.15m),
            Unit(UnitKind.Temperature, "Degree Fahrenheit", "°F", 5, 9, referencePoint: 32, minimumValue: -459.67m),
            Unit(UnitKind.Temperature, "Kelvin", "K", 1, referencePoint: 273.15m, minimumValue: 0)),

        new("Area",
            Unit(UnitKind.Area, "Square metre", "m²", 1),
            Unit(UnitKind.Area, "Square foot", "ft²", MetresPerFoot * MetresPerFoot),
            Unit(UnitKind.Area, "Square centimetre", "cm²", 0.0001m),
            Unit(UnitKind.Area, "Square kilometre", "km²", 1_000_000),
            Unit(UnitKind.Area, "Square inch", "in²", MetresPerInch * MetresPerInch),
            Unit(UnitKind.Area, "Square mile", "mi²", MetresPerMile * MetresPerMile),
            Unit(UnitKind.Area, "Hectare", "ha", 10_000),
            Unit(UnitKind.Area, "Acre", "ac", 43_560 * MetresPerFoot * MetresPerFoot)),

        new("Volume",
            Unit(UnitKind.Volume, "Litre", "L", 1),
            Unit(UnitKind.Volume, "US liquid gallon", "US gal", LitresPerUsGallon),
            Unit(UnitKind.Volume, "Millilitre", "mL", 0.001m),
            Unit(UnitKind.Volume, "Cubic metre", "m³", 1000),
            Unit(UnitKind.Volume, "Cubic centimetre", "cm³", 0.001m),
            Unit(UnitKind.Volume, "US liquid quart", "US qt", LitresPerUsGallon / 4),
            Unit(UnitKind.Volume, "US liquid pint", "US pt", LitresPerUsGallon / 8),
            Unit(UnitKind.Volume, "US customary cup", "US cup", LitresPerUsGallon / 16),
            Unit(UnitKind.Volume, "US fluid ounce", "US fl oz", LitresPerUsGallon / 128),
            Unit(UnitKind.Volume, "US customary tablespoon", "US tbsp", LitresPerUsGallon / 256),
            Unit(UnitKind.Volume, "US customary teaspoon", "US tsp", LitresPerUsGallon / 768),
            Unit(UnitKind.Volume, "Imperial gallon", "imp gal", LitresPerImperialGallon),
            Unit(UnitKind.Volume, "Imperial quart", "imp qt", LitresPerImperialGallon / 4),
            Unit(UnitKind.Volume, "Imperial pint", "imp pt", LitresPerImperialGallon / 8),
            Unit(UnitKind.Volume, "Imperial fluid ounce", "imp fl oz", LitresPerImperialGallon / 160)),

        new("Speed",
            Unit(UnitKind.Speed, "Kilometre per hour", "km/h", 1000, SecondsPerHour),
            Unit(UnitKind.Speed, "Mile per hour", "mph", MetresPerMile, SecondsPerHour),
            Unit(UnitKind.Speed, "Metre per second", "m/s", 1),
            Unit(UnitKind.Speed, "Foot per second", "ft/s", MetresPerFoot),
            Unit(UnitKind.Speed, "Knot", "kn", MetresPerNauticalMile, SecondsPerHour)),

        new("Time",
            Unit(UnitKind.Time, "Minute", "min", 60),
            Unit(UnitKind.Time, "Hour", "h", SecondsPerHour),
            Unit(UnitKind.Time, "Nanosecond", "ns", 0.000000001m),
            Unit(UnitKind.Time, "Microsecond", "μs", 0.000001m),
            Unit(UnitKind.Time, "Millisecond", "ms", 0.001m),
            Unit(UnitKind.Time, "Second", "s", 1),
            Unit(UnitKind.Time, "Day (24 hours)", "d", 24 * SecondsPerHour),
            Unit(UnitKind.Time, "Week (7 days)", "wk", 7 * 24 * SecondsPerHour)),

        new("Data Size",
            Unit(UnitKind.DataSize, "Megabyte", "MB", 1_000_000),
            Unit(UnitKind.DataSize, "Mebibyte", "MiB", 1_048_576),
            Unit(UnitKind.DataSize, "Bit", "bit", 1, 8),
            Unit(UnitKind.DataSize, "Byte", "B", 1),
            Unit(UnitKind.DataSize, "Kilobit", "kbit", 1000, 8),
            Unit(UnitKind.DataSize, "Megabit", "Mbit", 1_000_000, 8),
            Unit(UnitKind.DataSize, "Gigabit", "Gbit", 1_000_000_000, 8),
            Unit(UnitKind.DataSize, "Kilobyte", "kB", 1000),
            Unit(UnitKind.DataSize, "Gigabyte", "GB", 1_000_000_000),
            Unit(UnitKind.DataSize, "Terabyte", "TB", 1_000_000_000_000),
            Unit(UnitKind.DataSize, "Kibibyte", "KiB", 1024),
            Unit(UnitKind.DataSize, "Gibibyte", "GiB", 1_073_741_824),
            Unit(UnitKind.DataSize, "Tebibyte", "TiB", 1_099_511_627_776)),

        new("Pressure",
            Unit(UnitKind.Pressure, "Kilopascal", "kPa", 1000),
            Unit(UnitKind.Pressure, "Pound-force per square inch", "psi", KilogramsPerPound * StandardGravity, MetresPerInch * MetresPerInch),
            Unit(UnitKind.Pressure, "Pascal", "Pa", 1),
            Unit(UnitKind.Pressure, "Megapascal", "MPa", 1_000_000),
            Unit(UnitKind.Pressure, "Bar", "bar", 100_000),
            Unit(UnitKind.Pressure, "Millibar", "mbar", 100),
            Unit(UnitKind.Pressure, "Standard atmosphere", "atm", 101_325),
            Unit(UnitKind.Pressure, "Torr", "Torr", 101_325, 760)),

        new("Energy",
            Unit(UnitKind.Energy, "Kilowatt-hour", "kWh", 1000 * SecondsPerHour),
            Unit(UnitKind.Energy, "Megajoule", "MJ", 1_000_000),
            Unit(UnitKind.Energy, "Joule", "J", 1),
            Unit(UnitKind.Energy, "Kilojoule", "kJ", 1000),
            Unit(UnitKind.Energy, "Watt-hour", "Wh", SecondsPerHour),
            Unit(UnitKind.Energy, "Thermochemical calorie", "cal", 4.184m),
            Unit(UnitKind.Energy, "Thermochemical kilocalorie", "kcal", 4184))
    ]);

    /// <summary>Creates a unit with an optional fractional scale, reference point, and physical minimum.</summary>
    private static UnitDefinition Unit(UnitKind kind, string name, string symbol, decimal numerator, decimal denominator = 1,
        decimal referencePoint = 0, decimal? minimumValue = null) =>
        new(name, symbol, kind, numerator, denominator, referencePoint, minimumValue);
}

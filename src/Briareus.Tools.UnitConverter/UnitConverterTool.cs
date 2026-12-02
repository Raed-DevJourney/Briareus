using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.UnitConverter;

/// <summary>Registers the local measurement conversion workspace.</summary>
public sealed class UnitConverterTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "unit-converter";

    /// <inheritdoc />
    public string Name => "Unit Converter";

    /// <inheritdoc />
    public string Description => "Convert temperature, weight, distance, data sizes, and other measurements.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new UnitConverterView();
}

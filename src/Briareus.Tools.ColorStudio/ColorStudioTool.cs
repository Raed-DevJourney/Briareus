using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.ColorStudio;

/// <summary>Registers the offline color workspace with the Briareus host.</summary>
public sealed class ColorStudioTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "color-studio";

    /// <inheritdoc />
    public string Name => "Color Studio";

    /// <inheritdoc />
    public string Description => "Pick and convert colors, explore palettes, and check contrast.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new ColorStudioView();
}

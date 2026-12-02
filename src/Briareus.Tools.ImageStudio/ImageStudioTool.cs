using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.ImageStudio;

/// <summary>Registers the shared raster, vector, icon, and conversion workspaces.</summary>
public sealed class ImageStudioTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "image-studio";

    /// <inheritdoc />
    public string Name => "Image Studio";

    /// <inheritdoc />
    public string Description => "Paint, adjust images, preview SVG, package Windows icons, and resize or convert files.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new ImageStudioView();
}

using System.Windows.Media;

namespace Briareus.Tools.ImageStudio;

/// <summary>Describes the brush used for one whole stroke.</summary>
/// <param name="Size">The brush diameter in canvas pixels.</param>
/// <param name="Color">The paint color; its alpha multiplies the stroke opacity. Ignored when erasing.</param>
/// <param name="Opacity">The opacity of the finished stroke from 0 to 1.</param>
/// <param name="Erase">Whether the stroke removes paint instead of adding it.</param>
/// <param name="PixelAligned">Whether to draw discrete, fully covered pencil pixels rather than an antialiased brush.</param>
internal readonly record struct BrushSettings(double Size, Color Color, double Opacity, bool Erase, bool PixelAligned = false)
{
    /// <summary>The smallest brush diameter in pixels.</summary>
    internal const int MinimumSize = 1;

    /// <summary>The largest brush diameter in pixels.</summary>
    internal const int MaximumSize = 512;

    /// <summary>Gets the brush radius in pixels, kept inside the supported range.</summary>
    internal double Radius => Math.Clamp(Size, MinimumSize, MaximumSize) / 2;

    /// <summary>Gets the alpha, from 0 to 255, that a fully covered pixel receives from the stroke.</summary>
    internal int Strength => (int)Math.Round(255 * Math.Clamp(Opacity, 0, 1) * (Erase ? 1 : Color.A / 255d));
}
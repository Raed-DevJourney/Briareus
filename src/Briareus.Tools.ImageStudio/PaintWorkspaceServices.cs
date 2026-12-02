using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Xml;

namespace Briareus.Tools.ImageStudio;

/// <summary>Identifies what dragging on the paint canvas does.</summary>
internal enum PaintTool
{
    /// <summary>Paints a round stroke at the chosen size.</summary>
    Brush,
    /// <summary>Paints a one-pixel line aligned to the pixel grid.</summary>
    Pencil,
    /// <summary>Removes paint from the selected layer.</summary>
    Eraser,
    /// <summary>Copies the visible color under the pointer into the brush color.</summary>
    Eyedropper
}

/// <summary>Identifies how a status message should be presented.</summary>
internal enum PaintStatusKind
{
    /// <summary>The operation succeeded.</summary>
    Information,
    /// <summary>The operation succeeded but something needs attention.</summary>
    Warning,
    /// <summary>The operation did not happen.</summary>
    Error
}

/// <summary>Carries one status message from the paint workspace to its screen.</summary>
/// <param name="Message">The text to show and announce.</param>
/// <param name="Kind">How the message should be presented.</param>
internal sealed record PaintStatus(string Message, PaintStatusKind Kind);

/// <summary>Describes where and how the user chose to export a painting.</summary>
/// <param name="Path">The destination file, including any extension the user typed.</param>
/// <param name="SelectedFormat">The format selected in the dialog, used when the extension names no image type.</param>
internal sealed record PaintExportTarget(string Path, StudioImageFormat SelectedFormat);

/// <summary>Lets the paint workspace ask the user questions without knowing how the screen shows them.</summary>
/// <remarks>The screen implements this with Windows dialogs; tests implement it with prepared answers.</remarks>
internal interface IPaintWorkspaceDialogs
{
    /// <summary>Asks a yes-or-no question and returns whether the user agreed.</summary>
    bool Confirm(string message, string heading);

    /// <summary>Asks for an image to open and returns its path, or null when the user cancelled.</summary>
    string? ChooseImageToOpen();

    /// <summary>Asks where to export the painting and returns the choice, or null when the user cancelled.</summary>
    PaintExportTarget? ChooseExportTarget();
}

/// <summary>Represents one selectable color in the palette or the recent colors.</summary>
/// <param name="Name">The color's spoken name.</param>
/// <param name="Color">The color value.</param>
internal sealed record PaintSwatch(string Name, Color Color)
{
    /// <summary>Gets the color as hex text that the brush color field accepts.</summary>
    public string Hex { get; } = PaintColors.ToHex(Color);

    /// <summary>Gets the name and hex value, used as the tooltip and the accessible name.</summary>
    public string Label => $"{Name} {Hex}";

    /// <summary>Gets a brush that fills the swatch on screen.</summary>
    public Brush Fill { get; } = PaintColors.Freeze(new SolidColorBrush(Color));
}

/// <summary>Provides the built-in palette and color text conversion.</summary>
internal static class PaintColors
{
    /// <summary>Gets the built-in palette, ordered from neutrals through the hues.</summary>
    internal static IReadOnlyList<PaintSwatch> Palette { get; } =
    [
        new("Black", Color.FromRgb(0, 0, 0)), new("Dark gray", Color.FromRgb(85, 85, 85)),
        new("Gray", Color.FromRgb(160, 160, 160)), new("White", Color.FromRgb(255, 255, 255)),
        new("Red", Color.FromRgb(229, 57, 53)), new("Orange", Color.FromRgb(251, 140, 0)),
        new("Amber", Color.FromRgb(255, 202, 40)), new("Yellow", Color.FromRgb(255, 238, 88)),
        new("Lime", Color.FromRgb(156, 204, 101)), new("Green", Color.FromRgb(67, 160, 71)),
        new("Teal", Color.FromRgb(96, 201, 182)), new("Cyan", Color.FromRgb(38, 198, 218)),
        new("Blue", Color.FromRgb(30, 136, 229)), new("Indigo", Color.FromRgb(57, 73, 171)),
        new("Purple", Color.FromRgb(142, 36, 170)), new("Pink", Color.FromRgb(236, 64, 122)),
        new("Brown", Color.FromRgb(121, 85, 72)), new("Highlighter", Color.FromArgb(128, 255, 235, 59))
    ];

    /// <summary>Writes a color as #RRGGBB, or #RRGGBBAA when it is not fully opaque.</summary>
    internal static string ToHex(Color color) => color.A == 255
        ? string.Create(CultureInfo.InvariantCulture, $"#{color.R:X2}{color.G:X2}{color.B:X2}")
        : string.Create(CultureInfo.InvariantCulture, $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}");

    /// <summary>Makes a brush read-only so any thread can use it, and returns it.</summary>
    internal static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}

/// <summary>Provides the zoom levels of the paint canvas.</summary>
/// <remarks>A zoom of 1 shows one image pixel on one screen pixel.</remarks>
internal static class PaintZoom
{
    /// <summary>The smallest zoom.</summary>
    internal const double Minimum = 0.05;

    /// <summary>The largest zoom.</summary>
    internal const double Maximum = 32;

    /// <summary>The zoom from which a grid is drawn between image pixels.</summary>
    internal const double PixelGridFrom = 8;

    private static readonly double[] Levels = [0.05, 0.1, 0.25, 1 / 3d, 0.5, 2 / 3d, 1, 1.5, 2, 3, 4, 6, 8, 12, 16, 24, 32];

    /// <summary>Returns the next larger level, or the maximum.</summary>
    internal static double Next(double zoom) => Levels.FirstOrDefault(level => level > zoom * 1.001, Maximum);

    /// <summary>Returns the next smaller level, or the minimum.</summary>
    internal static double Previous(double zoom) => Levels.LastOrDefault(level => level < zoom * 0.999, Minimum);

    /// <summary>Returns the largest zoom at which the whole canvas fits the viewport; small canvases are enlarged.</summary>
    internal static double Fit(int canvasWidth, int canvasHeight, double viewportWidth, double viewportHeight) =>
        viewportWidth <= 0 || viewportHeight <= 0
            ? 1
            : Math.Clamp(Math.Min(viewportWidth / canvasWidth, viewportHeight / canvasHeight), Minimum, Maximum);

    /// <summary>Keeps a zoom inside the supported range.</summary>
    internal static double Clamp(double zoom) => Math.Clamp(zoom, Minimum, Maximum);
}

/// <summary>Recognizes the failures a workspace reports to the user instead of treating as a defect.</summary>
internal static class ImageStudioErrors
{
    /// <summary>Returns whether the error is malformed input, an image codec failure, or a local file problem.</summary>
    internal static bool IsExpected(Exception error) => error is
        ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or
        FormatException or XmlException or NotSupportedException or COMException or DecoderFallbackException;

    /// <summary>Parses a required whole number within a range, written with plain digits.</summary>
    internal static int ReadInteger(string text, string name, int minimum, int maximum) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= minimum && value <= maximum
            ? value
            : throw new FormatException($"{name} must be an integer from {minimum:N0} to {maximum:N0}.");
}
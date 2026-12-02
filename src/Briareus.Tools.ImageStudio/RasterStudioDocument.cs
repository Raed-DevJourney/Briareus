using System.Windows;
using System.Windows.Media;

namespace Briareus.Tools.ImageStudio;

/// <summary>Identifies individual raster adjustments.</summary>
internal enum RasterStudioFilter
{
    /// <summary>Converts visible color to luminance.</summary>
    Grayscale,
    /// <summary>Inverts visible color and preserves alpha.</summary>
    Invert,
    /// <summary>Adds a warm photographic tone.</summary>
    Sepia,
    /// <summary>Adjusts luminance by the selected amount.</summary>
    Brightness,
    /// <summary>Averages neighboring pixels using a three-by-three kernel.</summary>
    BoxBlur
}

/// <summary>Represents a paint layer and its display state.</summary>
internal sealed class RasterStudioLayer(string name, byte[] pixels)
{
    /// <summary>Gets the display name.</summary>
    public string Name { get; } = name;

    /// <summary>Gets or sets whether the layer participates in the composite.</summary>
    internal bool Visible { get; set; } = true;

    /// <summary>Gets or sets the layer opacity from 0 to 255.</summary>
    internal byte Opacity { get; set; } = 255;

    /// <summary>Gets the owned premultiplied pixel storage, which is edited in place.</summary>
    internal byte[] Pixels { get; } = pixels;
}

/// <summary>Manages the layers of one painting, its brush strokes and filters, and its undo history.</summary>
/// <remarks>
/// Layers hold premultiplied BGRA pixels. A brush stroke is tracked in a coverage map for as long as the pointer is
/// down, and each touched pixel is recomputed from the pixel it had before the stroke. Overlapping parts of one
/// stroke therefore never build up, and the stroke opacity is applied exactly once.
/// </remarks>
internal sealed class RasterStudioDocument
{
    /// <summary>The largest canvas area in pixels; a 5K screenshot (5120 × 2880) fits.</summary>
    internal const int MaximumPaintPixels = ImageStudioImaging.MaximumPixels;

    /// <summary>The largest number of layers on a small canvas.</summary>
    internal const int MaximumLayers = 8;

    /// <summary>The memory all layers of one painting may occupy together.</summary>
    internal const long MaximumLayerBytes = 384L * 1024 * 1024;

    private const int ParallelPixelThreshold = 262_144;
    private readonly List<RasterStudioLayer> layers = [];
    private readonly RasterStudioHistory history = new();
    private readonly double dpi;
    private byte[]? coverage;
    private ActiveStroke? stroke;
    private int nextLayer = 1;

    /// <summary>Starts a new paint document from an existing raster frame.</summary>
    internal RasterStudioDocument(StudioRaster image)
    {
        ImageStudioImaging.ValidateSize(image.Width, image.Height, MaximumPaintPixels);
        Width = image.Width;
        Height = image.Height;
        dpi = image.Dpi;
        layers.Add(new RasterStudioLayer("Background", (byte[])image.Pixels.Clone()));
    }

    /// <summary>Gets the canvas width in pixels.</summary>
    internal int Width { get; }

    /// <summary>Gets the canvas height in pixels.</summary>
    internal int Height { get; }

    /// <summary>Gets the resolution the painting is saved with.</summary>
    internal double Dpi => dpi;

    /// <summary>Gets the bottom-to-top list of available layers.</summary>
    internal IReadOnlyList<RasterStudioLayer> Layers => layers;

    /// <summary>Gets the number of layers this canvas size allows within the layer memory budget.</summary>
    internal int LayerLimit => (int)Math.Clamp(MaximumLayerBytes / ((long)Width * Height * 4), 1, MaximumLayers);

    /// <summary>Gets whether editing history contains a prior state.</summary>
    internal bool CanUndo => history.CanUndo;

    /// <summary>Gets whether editing history contains a forward state.</summary>
    internal bool CanRedo => history.CanRedo;

    /// <summary>Creates a pixel canvas with a transparent background.</summary>
    internal static RasterStudioDocument Create(int width, int height)
    {
        ImageStudioImaging.ValidateSize(width, height, MaximumPaintPixels);
        return new RasterStudioDocument(new StudioRaster(width, height, new byte[checked(width * height * 4)]));
    }

    /// <summary>Adds one transparent layer at the top of the canvas.</summary>
    internal RasterStudioLayer AddLayer()
    {
        if (layers.Count >= LayerLimit)
        {
            throw new InvalidOperationException($"A painting of this size can contain up to {LayerLimit} layers.");
        }

        EndStroke();
        var layer = new RasterStudioLayer($"Paint {nextLayer++}", new byte[Width * Height * 4]);
        layers.Add(layer);
        history.ClearRedo();
        return layer;
    }

    /// <summary>Removes a chosen layer while retaining at least one canvas layer.</summary>
    internal void RemoveLayer(RasterStudioLayer layer)
    {
        if (layers.Count <= 1)
        {
            throw new InvalidOperationException("Keep at least one layer in the painting.");
        }

        EndStroke();
        if (layers.Remove(layer))
        {
            history.Forget(layer);
        }
    }

    /// <summary>Starts one brush stroke on a layer; every segment until <see cref="EndStroke"/> belongs to it.</summary>
    internal void BeginStroke(RasterStudioLayer layer, BrushSettings brush)
    {
        EndStroke();
        stroke = new ActiveStroke(Record(layer), brush);
        coverage ??= new byte[Width * Height];
    }

    /// <summary>Extends the current stroke along a straight segment and returns the canvas area it may have changed.</summary>
    internal Int32Rect DrawStroke(Point from, Point to)
    {
        var active = stroke ?? throw new InvalidOperationException("Begin a stroke before drawing.");
        if (!double.IsFinite(from.X) || !double.IsFinite(from.Y) || !double.IsFinite(to.X) || !double.IsFinite(to.Y))
        {
            throw new ArgumentException("Stroke positions must be finite canvas coordinates.");
        }

        if (active.Brush.Strength == 0)
        {
            return Int32Rect.Empty;
        }

        if (active.Brush.PixelAligned)
        {
            return DrawPencil(active, from, to);
        }

        var reach = active.Brush.Radius + 0.5;
        var left = Math.Max(0, (int)Math.Floor(Math.Min(from.X, to.X) - reach));
        var top = Math.Max(0, (int)Math.Floor(Math.Min(from.Y, to.Y) - reach));
        var right = Math.Min(Width - 1, (int)Math.Ceiling(Math.Max(from.X, to.X) + reach));
        var bottom = Math.Min(Height - 1, (int)Math.Ceiling(Math.Max(from.Y, to.Y) + reach));
        if (left > right || top > bottom)
        {
            return Int32Rect.Empty;
        }

        var area = new Int32Rect(left, top, right - left + 1, bottom - top + 1);
        var segment = new StrokeSegment(from, to, reach);
        var changed = false;
        for (var row = top / RasterEditRecorder.TileSize; row <= bottom / RasterEditRecorder.TileSize; row++)
        {
            for (var column = left / RasterEditRecorder.TileSize; column <= right / RasterEditRecorder.TileSize; column++)
            {
                changed |= PaintTile(active, segment, area, column, row);
            }
        }

        active.Area = RasterGeometry.Union(active.Area, area);
        return changed ? area : Int32Rect.Empty;
    }

    /// <summary>Draws a clipped Bresenham line of whole pixels, without diagonal antialiasing or off-canvas iteration.</summary>
    private Int32Rect DrawPencil(ActiveStroke active, Point from, Point to)
    {
        var start = new Point(Math.Floor(from.X), Math.Floor(from.Y));
        var delta = new Vector(Math.Floor(to.X) - start.X, Math.Floor(to.Y) - start.Y);
        var first = 0d;
        var last = 1d;
        if (!ClipAxis(start.X, delta.X, Width - 1, ref first, ref last) ||
            !ClipAxis(start.Y, delta.Y, Height - 1, ref first, ref last))
        {
            return Int32Rect.Empty;
        }

        var x = Math.Clamp((int)Math.Round(start.X + first * delta.X), 0, Width - 1);
        var y = Math.Clamp((int)Math.Round(start.Y + first * delta.Y), 0, Height - 1);
        var endX = Math.Clamp((int)Math.Round(start.X + last * delta.X), 0, Width - 1);
        var endY = Math.Clamp((int)Math.Round(start.Y + last * delta.Y), 0, Height - 1);
        var dx = Math.Abs(endX - x);
        var dy = -Math.Abs(endY - y);
        var stepX = x < endX ? 1 : -1;
        var stepY = y < endY ? 1 : -1;
        var error = dx + dy;
        var changed = Int32Rect.Empty;

        while (true)
        {
            var column = x / RasterEditRecorder.TileSize;
            var row = y / RasterEditRecorder.TileSize;
            var original = active.Recorder.Original(column, row);
            var pixel = new Int32Rect(x, y, 1, 1);
            active.Area = RasterGeometry.Union(active.Area, pixel);
            if (WriteCoveredPixel(active, x, y, 255, column, row, active.Recorder.Bounds(column, row), ref original))
            {
                changed = RasterGeometry.Union(changed, pixel);
            }

            if (x == endX && y == endY)
            {
                return changed;
            }

            var doubled = 2 * error;
            if (doubled >= dy)
            {
                error += dy;
                x += stepX;
            }

            if (doubled <= dx)
            {
                error += dx;
                y += stepY;
            }
        }
    }

    /// <summary>Clips a parameterized segment against one canvas axis.</summary>
    private static bool ClipAxis(double start, double delta, int maximum, ref double first, ref double last)
    {
        if (delta == 0)
        {
            return start >= 0 && start <= maximum;
        }

        var enter = -start / delta;
        var exit = (maximum - start) / delta;
        first = Math.Max(first, Math.Min(enter, exit));
        last = Math.Min(last, Math.Max(enter, exit));
        return first <= last;
    }

    /// <summary>Finishes the current stroke and makes it one undo step. Does nothing when no stroke is active.</summary>
    internal void EndStroke()
    {
        if (stroke is not { } active)
        {
            return;
        }

        stroke = null;
        for (var y = active.Area.Y; y < active.Area.Y + active.Area.Height; y++)
        {
            coverage.AsSpan(y * Width + active.Area.X, active.Area.Width).Clear();
        }

        if (active.Recorder.Finish() is { } edit)
        {
            history.Record(edit);
        }
    }

    /// <summary>Applies a pixel adjustment to the selected raster layer as one undo step.</summary>
    internal void ApplyFilter(RasterStudioLayer layer, RasterStudioFilter filter, int strength)
    {
        if (!Enum.IsDefined(filter))
        {
            throw new ArgumentOutOfRangeException(nameof(filter), "Select a supported filter.");
        }

        EndStroke();
        var recorder = Record(layer);
        recorder.SaveAll();
        var pixels = layer.Pixels;
        if (filter == RasterStudioFilter.BoxBlur)
        {
            BlurPixels(pixels).CopyTo(pixels, 0);
        }
        else
        {
            AdjustColors(pixels, filter, strength);
        }

        history.Record(recorder.Finish()!);
    }

    /// <summary>Restores one earlier edit and reports the layer and area it changed.</summary>
    internal RasterStudioChange? Undo()
    {
        EndStroke();
        return history.Undo();
    }

    /// <summary>Restores one undone edit and reports the layer and area it changed.</summary>
    internal RasterStudioChange? Redo()
    {
        EndStroke();
        return history.Redo();
    }

    /// <summary>Builds a flattened copy of the visible layers using source-over compositing.</summary>
    internal StudioRaster Composite()
    {
        var pixels = new byte[Width * Height * 4];
        CompositeRegion(new Int32Rect(0, 0, Width, Height), pixels, Width * 4);
        return new StudioRaster(Width, Height, pixels, dpi);
    }

    /// <summary>Flattens one area of the visible layers into a caller-owned buffer.</summary>
    /// <param name="region">The canvas area to flatten; it must lie inside the canvas.</param>
    /// <param name="destination">The buffer that receives premultiplied BGRA rows, starting at its first byte.</param>
    /// <param name="stride">The number of bytes from one destination row to the next.</param>
    internal void CompositeRegion(Int32Rect region, byte[] destination, int stride)
    {
        if (region.X < 0 || region.Y < 0 || region.X + region.Width > Width || region.Y + region.Height > Height)
        {
            throw new ArgumentOutOfRangeException(nameof(region), "The area must lie inside the canvas.");
        }

        var visible = layers.Where(layer => layer.Visible && layer.Opacity > 0).ToArray();
        void Row(int row) => CompositeRow(visible, (region.Y + row) * Width + region.X, destination.AsSpan(row * stride, region.Width * 4));

        if ((long)region.Width * region.Height >= ParallelPixelThreshold)
        {
            Parallel.For(0, region.Height, Row);
            return;
        }

        for (var row = 0; row < region.Height; row++)
        {
            Row(row);
        }
    }

    /// <summary>Returns the visible color at one canvas pixel, with straight (not premultiplied) channels.</summary>
    internal Color SampleColor(int x, int y)
    {
        var pixel = new byte[4];
        CompositeRegion(new Int32Rect(Math.Clamp(x, 0, Width - 1), Math.Clamp(y, 0, Height - 1), 1, 1), pixel, 4);
        var alpha = pixel[3];
        return alpha == 0
            ? Color.FromArgb(0, 0, 0, 0)
            : Color.FromArgb(alpha, Straight(pixel[2], alpha), Straight(pixel[1], alpha), Straight(pixel[0], alpha));
    }

    /// <summary>Checks that the layer belongs to this painting and starts recording an edit to it.</summary>
    private RasterEditRecorder Record(RasterStudioLayer layer) => layers.Contains(layer)
        ? new RasterEditRecorder(layer, Width, Height)
        : throw new ArgumentException("Select a layer in the active painting.");

    /// <summary>Paints the part of a stroke segment that falls inside one tile.</summary>
    private bool PaintTile(ActiveStroke active, StrokeSegment segment, Int32Rect area, int column, int row)
    {
        var recorder = active.Recorder;
        var bounds = recorder.Bounds(column, row);
        var left = Math.Max(area.X, bounds.X);
        var top = Math.Max(area.Y, bounds.Y);
        var right = Math.Min(area.X + area.Width, bounds.X + bounds.Width);
        var bottom = Math.Min(area.Y + area.Height, bounds.Y + bounds.Height);
        var original = recorder.Original(column, row);
        var changed = false;

        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                changed |= WriteCoveredPixel(active, x, y, segment.Coverage(x + 0.5, y + 0.5), column, row, bounds, ref original);
            }
        }

        return changed;
    }

    /// <summary>Applies increased stroke coverage and records a tile only when a pixel actually changes.</summary>
    private bool WriteCoveredPixel(ActiveStroke active, int x, int y, byte covered, int column, int row, Int32Rect bounds, ref byte[]? original)
    {
        var index = y * Width + x;
        if (covered <= coverage![index])
        {
            return false;
        }

        coverage[index] = covered;
        var pixel = active.Recorder.Layer.Pixels.AsSpan(index * 4, 4);
        ReadOnlySpan<byte> before = original is null
            ? pixel
            : original.AsSpan(((y - bounds.Y) * bounds.Width + x - bounds.X) * 4, 4);
        Span<byte> painted = stackalloc byte[4];
        WriteBrushPixel(painted, before, Multiply(covered, active.Brush.Strength), active.Brush);
        if (painted.SequenceEqual(pixel))
        {
            return false;
        }

        original ??= active.Recorder.Save(column, row);
        painted.CopyTo(pixel);
        return true;
    }

    /// <summary>Writes one pixel as the pre-stroke pixel covered by, or erased by, the stroke at the given alpha.</summary>
    private static void WriteBrushPixel(Span<byte> pixel, ReadOnlySpan<byte> before, int alpha, BrushSettings brush)
    {
        var inverse = 255 - alpha;
        var color = brush.Color;
        pixel[0] = (byte)((brush.Erase ? 0 : Multiply(color.B, alpha)) + Multiply(before[0], inverse));
        pixel[1] = (byte)((brush.Erase ? 0 : Multiply(color.G, alpha)) + Multiply(before[1], inverse));
        pixel[2] = (byte)((brush.Erase ? 0 : Multiply(color.R, alpha)) + Multiply(before[2], inverse));
        pixel[3] = (byte)((brush.Erase ? 0 : alpha) + Multiply(before[3], inverse));
    }

    /// <summary>Applies a per-pixel color adjustment in place and keeps each pixel's alpha.</summary>
    private static void AdjustColors(byte[] pixels, RasterStudioFilter filter, int strength)
    {
        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            var alpha = pixels[offset + 3];
            var blue = pixels[offset];
            var green = pixels[offset + 1];
            var red = pixels[offset + 2];
            switch (filter)
            {
                case RasterStudioFilter.Grayscale:
                    pixels.AsSpan(offset, 3).Fill(ClampChannel(0.0722 * blue + 0.7152 * green + 0.2126 * red, alpha));
                    break;
                case RasterStudioFilter.Invert:
                    pixels[offset] = (byte)Math.Max(0, alpha - blue);
                    pixels[offset + 1] = (byte)Math.Max(0, alpha - green);
                    pixels[offset + 2] = (byte)Math.Max(0, alpha - red);
                    break;
                case RasterStudioFilter.Sepia:
                    pixels[offset] = ClampChannel(red * 0.272 + green * 0.534 + blue * 0.131, alpha);
                    pixels[offset + 1] = ClampChannel(red * 0.349 + green * 0.686 + blue * 0.168, alpha);
                    pixels[offset + 2] = ClampChannel(red * 0.393 + green * 0.769 + blue * 0.189, alpha);
                    break;
                case RasterStudioFilter.Brightness:
                    var change = Math.Clamp(strength, -100, 100) / 100d * alpha;
                    pixels[offset] = ClampChannel(blue + change, alpha);
                    pixels[offset + 1] = ClampChannel(green + change, alpha);
                    pixels[offset + 2] = ClampChannel(red + change, alpha);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(filter));
            }
        }
    }

    /// <summary>Blends one row of every visible layer, bottom to top, into a cleared destination row.</summary>
    private static void CompositeRow(RasterStudioLayer[] visible, int firstPixel, Span<byte> destination)
    {
        destination.Clear();
        foreach (var layer in visible)
        {
            var source = layer.Pixels.AsSpan(firstPixel * 4, destination.Length);
            var opacity = layer.Opacity;
            for (var offset = 0; offset < destination.Length; offset += 4)
            {
                var alpha = Multiply(source[offset + 3], opacity);
                if (alpha == 0)
                {
                    continue;
                }

                if (alpha == 255)
                {
                    source.Slice(offset, 4).CopyTo(destination[offset..]);
                    continue;
                }

                var inverse = 255 - alpha;
                for (var channel = 0; channel < 4; channel++)
                {
                    destination[offset + channel] = (byte)(Multiply(source[offset + channel], opacity) + Multiply(destination[offset + channel], inverse));
                }
            }
        }
    }

    /// <summary>Copies the neighboring premultiplied samples into a new blurred buffer.</summary>
    private byte[] BlurPixels(byte[] source)
    {
        var pixels = new byte[source.Length];
        for (var y = 0; y < Height; y++)
        {
            var firstRow = Math.Max(0, y - 1);
            var lastRow = Math.Min(Height - 1, y + 1);
            for (var x = 0; x < Width; x++)
            {
                var firstColumn = Math.Max(0, x - 1);
                var lastColumn = Math.Min(Width - 1, x + 1);
                var count = (lastRow - firstRow + 1) * (lastColumn - firstColumn + 1);
                var output = (y * Width + x) * 4;
                for (var channel = 0; channel < 4; channel++)
                {
                    var sum = 0;
                    for (var row = firstRow; row <= lastRow; row++)
                    {
                        for (var column = firstColumn; column <= lastColumn; column++)
                        {
                            sum += source[(row * Width + column) * 4 + channel];
                        }
                    }

                    pixels[output + channel] = (byte)((sum + count / 2) / count);
                }
            }
        }

        return pixels;
    }

    /// <summary>Rounds a normalized eight-bit product.</summary>
    private static int Multiply(int channel, int weight) => (channel * weight + 127) / 255;

    /// <summary>Rounds a color channel without exceeding its premultiplied alpha.</summary>
    private static byte ClampChannel(double value, byte alpha) => (byte)Math.Clamp(Math.Round(value), 0, alpha);

    /// <summary>Converts a premultiplied channel back to its straight value.</summary>
    private static byte Straight(byte channel, byte alpha) => (byte)Math.Min(255, (channel * 255 + alpha / 2) / alpha);

    /// <summary>Holds the state of the stroke that is being painted.</summary>
    private sealed class ActiveStroke(RasterEditRecorder recorder, BrushSettings brush)
    {
        /// <summary>Gets the recorder that copies each tile before the stroke first changes it.</summary>
        internal RasterEditRecorder Recorder { get; } = recorder;

        /// <summary>Gets the brush the whole stroke is painted with.</summary>
        internal BrushSettings Brush { get; } = brush;

        /// <summary>Gets or sets the canvas area the stroke has reached so far.</summary>
        internal Int32Rect Area { get; set; } = Int32Rect.Empty;
    }

    /// <summary>Measures how much of a pixel a round-capped line segment covers.</summary>
    private readonly struct StrokeSegment(Point from, Point to, double reach)
    {
        private readonly double lengthSquared = (to - from).LengthSquared;

        /// <summary>Returns the coverage, from 0 to 255, of the pixel whose center is at the given position.</summary>
        internal byte Coverage(double x, double y)
        {
            var along = lengthSquared == 0
                ? 0
                : Math.Clamp(((x - from.X) * (to.X - from.X) + (y - from.Y) * (to.Y - from.Y)) / lengthSquared, 0, 1);
            var horizontal = x - (from.X + (to.X - from.X) * along);
            var vertical = y - (from.Y + (to.Y - from.Y) * along);
            var squared = horizontal * horizontal + vertical * vertical;
            return squared >= reach * reach
                ? (byte)0
                : (byte)Math.Round(255 * Math.Clamp(reach - Math.Sqrt(squared), 0, 1));
        }
    }
}
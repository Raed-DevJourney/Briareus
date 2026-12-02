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

    /// <summary>Gets or sets the owned premultiplied pixel storage.</summary>
    internal byte[] Pixels { get; set; } = pixels;
}

/// <summary>Manages the local raster layers and bounded paint and filter undo history.</summary>
internal sealed class RasterStudioDocument
{
    internal const int MaximumPaintPixels = 4_194_304;
    internal const int MaximumLayers = 8;
    private const int MaximumHistoryEntries = 20;
    private const long MaximumHistoryBytes = 72L * 1024 * 1024;
    private readonly List<RasterStudioLayer> layers = [];
    private readonly LinkedList<LayerEdit> undo = [];
    private readonly LinkedList<LayerEdit> redo = [];
    private readonly double dpi;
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

    /// <summary>Gets the bottom-to-top list of available layers.</summary>
    internal IReadOnlyList<RasterStudioLayer> Layers => layers;

    /// <summary>Gets whether editing history contains a prior state.</summary>
    internal bool CanUndo => undo.Count != 0;

    /// <summary>Gets whether editing history contains a forward state.</summary>
    internal bool CanRedo => redo.Count != 0;

    /// <summary>Creates a pixel canvas with a transparent background.</summary>
    internal static RasterStudioDocument Create(int width, int height)
    {
        ImageStudioImaging.ValidateSize(width, height, MaximumPaintPixels);
        return new RasterStudioDocument(new StudioRaster(width, height, new byte[checked(width * height * 4)]));
    }

    /// <summary>Adds one transparent layer at the top of the canvas.</summary>
    internal RasterStudioLayer AddLayer()
    {
        if (layers.Count == MaximumLayers)
        {
            throw new InvalidOperationException($"A painting can contain up to {MaximumLayers} layers.");
        }

        var layer = new RasterStudioLayer($"Paint {nextLayer++}", new byte[Width * Height * 4]);
        layers.Add(layer);
        redo.Clear();
        return layer;
    }

    /// <summary>Removes a chosen layer while retaining at least one canvas layer.</summary>
    internal void RemoveLayer(RasterStudioLayer layer)
    {
        if (layers.Count <= 1)
        {
            throw new InvalidOperationException("Keep at least one layer in the painting.");
        }

        if (layers.Remove(layer))
        {
            RemoveLayerEdits(undo, layer);
            RemoveLayerEdits(redo, layer);
        }
    }

    /// <summary>Saves the editing layer before a brush stroke begins.</summary>
    internal void BeginEdit(RasterStudioLayer layer)
    {
        if (!layers.Contains(layer))
        {
            throw new ArgumentException("Select a layer in the active painting.");
        }

        AddSnapshot(undo, new LayerEdit(layer, (byte[])layer.Pixels.Clone()));
        redo.Clear();
    }

    /// <summary>Paints a sampled straight segment with a round brush or alpha eraser.</summary>
    internal void DrawSegment(RasterStudioLayer layer, Point from, Point to, double size, Color color, double opacity, bool erase)
    {
        var distance = (to - from).Length;
        var radius = Math.Clamp(size, 1, 192) / 2;
        var steps = Math.Max(1, (int)Math.Ceiling(distance / Math.Max(1, radius * 0.4)));
        var alpha = Math.Clamp(opacity, 0, 1) * (erase ? 1 : color.A / 255d);
        if (distance == 0)
        {
            Stamp(layer.Pixels, from.X, from.Y, radius, color, alpha, erase);
            return;
        }

        for (var index = 1; index <= steps; index++)
        {
            var position = index / (double)steps;
            Stamp(layer.Pixels, from.X + (to.X - from.X) * position, from.Y + (to.Y - from.Y) * position,
                radius, color, alpha, erase);
        }
    }

    /// <summary>Applies a pixel adjustment to the selected raster layer.</summary>
    internal void ApplyFilter(RasterStudioLayer layer, RasterStudioFilter filter, int strength)
    {
        BeginEdit(layer);
        var pixels = layer.Pixels;
        if (filter == RasterStudioFilter.BoxBlur)
        {
            layer.Pixels = BlurPixels(pixels);
            return;
        }

        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            var alpha = pixels[offset + 3];
            var blue = pixels[offset];
            var green = pixels[offset + 1];
            var red = pixels[offset + 2];
            var luminance = ClampChannel(0.0722 * blue + 0.7152 * green + 0.2126 * red, alpha);
            switch (filter)
            {
                case RasterStudioFilter.Grayscale:
                    pixels.AsSpan(offset, 3).Fill(luminance);
                    break;
                case RasterStudioFilter.Invert:
                    pixels[offset] = (byte)(alpha - blue);
                    pixels[offset + 1] = (byte)(alpha - green);
                    pixels[offset + 2] = (byte)(alpha - red);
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

    /// <summary>Restores one earlier layer edit and returns the affected layer.</summary>
    internal RasterStudioLayer? Undo() => SwapSnapshot(undo, redo);

    /// <summary>Restores one later layer edit and returns the affected layer.</summary>
    internal RasterStudioLayer? Redo() => SwapSnapshot(redo, undo);

    /// <summary>Builds a flattened view of the visible layers using source-over compositing.</summary>
    internal StudioRaster Composite()
    {
        var pixels = new byte[Width * Height * 4];
        foreach (var layer in layers)
        {
            if (layer.Visible && layer.Opacity > 0)
            {
                CompositeLayer(pixels, layer);
            }
        }

        return new StudioRaster(Width, Height, pixels, dpi);
    }

    /// <summary>Blends one visible layer into the accumulated premultiplied output.</summary>
    private static void CompositeLayer(byte[] destination, RasterStudioLayer layer)
    {
        for (var offset = 0; offset < destination.Length; offset += 4)
        {
            var alpha = Multiply(layer.Pixels[offset + 3], layer.Opacity);
            if (alpha == 0)
            {
                continue;
            }

            var inverse = 255 - alpha;
            for (var channel = 0; channel < 4; channel++)
            {
                var original = Multiply(layer.Pixels[offset + channel], layer.Opacity);
                destination[offset + channel] = (byte)(original + Multiply(destination[offset + channel], inverse));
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

    /// <summary>Applies one anti-aliased round brush dab with the current opacity.</summary>
    private void Stamp(byte[] pixels, double centerX, double centerY, double radius, Color color, double opacity, bool erase)
    {
        var left = Math.Max(0, (int)Math.Floor(centerX - radius - 0.5));
        var top = Math.Max(0, (int)Math.Floor(centerY - radius - 0.5));
        var right = Math.Min(Width - 1, (int)Math.Ceiling(centerX + radius + 0.5));
        var bottom = Math.Min(Height - 1, (int)Math.Ceiling(centerY + radius + 0.5));
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var horizontal = x + 0.5 - centerX;
                var vertical = y + 0.5 - centerY;
                var distance = Math.Sqrt(horizontal * horizontal + vertical * vertical);
                var coverage = Math.Clamp(radius + 0.5 - distance, 0, 1);
                var alpha = (int)Math.Round(255 * opacity * coverage);
                if (alpha > 0)
                {
                    WriteBrushPixel(pixels.AsSpan((y * Width + x) * 4, 4), alpha, color, erase);
                }
            }
        }
    }

    /// <summary>Composites brush color or subtracts opacity from one premultiplied pixel.</summary>
    private static void WriteBrushPixel(Span<byte> pixel, int alpha, Color color, bool erase)
    {
        var inverse = 255 - alpha;
        pixel[0] = (byte)((erase ? 0 : Multiply(color.B, alpha)) + Multiply(pixel[0], inverse));
        pixel[1] = (byte)((erase ? 0 : Multiply(color.G, alpha)) + Multiply(pixel[1], inverse));
        pixel[2] = (byte)((erase ? 0 : Multiply(color.R, alpha)) + Multiply(pixel[2], inverse));
        pixel[3] = (byte)((erase ? 0 : alpha) + Multiply(pixel[3], inverse));
    }

    /// <summary>Moves the current buffer to the other history and restores the requested buffer.</summary>
    private static RasterStudioLayer? SwapSnapshot(LinkedList<LayerEdit> source, LinkedList<LayerEdit> destination)
    {
        if (source.Last is not { } entry)
        {
            return null;
        }

        source.RemoveLast();
        var (layer, pixels) = entry.Value;
        AddSnapshot(destination, new LayerEdit(layer, layer.Pixels));
        layer.Pixels = pixels;
        return layer;
    }

    /// <summary>Retains only the latest edit snapshots that fit the history limits.</summary>
    private static void AddSnapshot(LinkedList<LayerEdit> history, LayerEdit edit)
    {
        history.AddLast(edit);
        var limit = Math.Min(MaximumHistoryEntries, MaximumHistoryBytes / edit.Pixels.Length);
        while (history.Count > limit)
        {
            history.RemoveFirst();
        }
    }

    /// <summary>Drops snapshots that refer to a removed layer.</summary>
    private static void RemoveLayerEdits(LinkedList<LayerEdit> history, RasterStudioLayer layer)
    {
        for (var node = history.First; node is not null;)
        {
            var next = node.Next;
            if (node.Value.Layer == layer)
            {
                history.Remove(node);
            }

            node = next;
        }
    }

    /// <summary>Rounds a normalized eight-bit product.</summary>
    private static int Multiply(int channel, int weight) => (channel * weight + 127) / 255;

    /// <summary>Rounds a color channel without exceeding its premultiplied alpha.</summary>
    private static byte ClampChannel(double value, byte alpha) => (byte)Math.Clamp(Math.Round(value), 0, alpha);

    /// <summary>Holds a restore point for one layer.</summary>
    private sealed record LayerEdit(RasterStudioLayer Layer, byte[] Pixels);
}

using System.Windows;

namespace Briareus.Tools.ImageStudio;

/// <summary>Reports which layer and which part of the canvas an undo or redo step changed.</summary>
/// <param name="Layer">The layer whose pixels were restored.</param>
/// <param name="Region">The canvas area that needs to be redrawn.</param>
internal sealed record RasterStudioChange(RasterStudioLayer Layer, Int32Rect Region);

/// <summary>Holds the earlier pixels of one square block of a layer.</summary>
/// <param name="Bounds">The canvas area the block covers.</param>
/// <param name="Pixels">The block's premultiplied BGRA pixels, row by row.</param>
internal readonly record struct RasterTile(Int32Rect Bounds, byte[] Pixels);

/// <summary>Copies the blocks of a layer that an edit is about to change, so the edit can be undone.</summary>
/// <remarks>
/// A layer is divided into square tiles. Only the tiles an edit touches are copied, which keeps one brush stroke
/// on a large canvas to a few hundred kilobytes instead of a copy of the whole layer.
/// </remarks>
internal sealed class RasterEditRecorder
{
    /// <summary>The width and height of a tile in pixels.</summary>
    internal const int TileSize = 256;

    private readonly RasterStudioLayer layer;
    private readonly int width;
    private readonly int height;
    private readonly int columns;
    private readonly byte[]?[] saved;
    private readonly List<RasterTile> tiles = [];

    /// <summary>Starts recording an edit to one layer of a canvas with the given size.</summary>
    internal RasterEditRecorder(RasterStudioLayer layer, int width, int height)
    {
        this.layer = layer;
        this.width = width;
        this.height = height;
        columns = (width + TileSize - 1) / TileSize;
        saved = new byte[columns * ((height + TileSize - 1) / TileSize)][];
    }

    /// <summary>Gets the layer being edited.</summary>
    internal RasterStudioLayer Layer => layer;

    /// <summary>Returns the canvas area covered by the tile in the given column and row.</summary>
    internal Int32Rect Bounds(int column, int row)
    {
        var x = column * TileSize;
        var y = row * TileSize;
        return new Int32Rect(x, y, Math.Min(TileSize, width - x), Math.Min(TileSize, height - y));
    }

    /// <summary>Returns the tile's pixels as they were before the edit, or null when the edit has not changed it.</summary>
    internal byte[]? Original(int column, int row) => saved[row * columns + column];

    /// <summary>Copies the tile before its first change and returns the copy.</summary>
    internal byte[] Save(int column, int row)
    {
        var index = row * columns + column;
        if (saved[index] is { } existing)
        {
            return existing;
        }

        var bounds = Bounds(column, row);
        var copy = new byte[bounds.Width * bounds.Height * 4];
        for (var line = 0; line < bounds.Height; line++)
        {
            layer.Pixels.AsSpan(((bounds.Y + line) * width + bounds.X) * 4, bounds.Width * 4).CopyTo(copy.AsSpan(line * bounds.Width * 4));
        }

        saved[index] = copy;
        tiles.Add(new RasterTile(bounds, copy));
        return copy;
    }

    /// <summary>Copies every tile, for an edit that changes the whole layer.</summary>
    internal void SaveAll()
    {
        for (var index = 0; index < saved.Length; index++)
        {
            Save(index % columns, index / columns);
        }
    }

    /// <summary>Returns the recorded edit, or null when nothing was changed.</summary>
    internal RasterLayerEdit? Finish() => tiles.Count == 0 ? null : new RasterLayerEdit(layer, tiles, width);
}

/// <summary>Holds the tiles one edit changed and can exchange them with the layer's current pixels.</summary>
internal sealed class RasterLayerEdit
{
    private readonly IReadOnlyList<RasterTile> tiles;
    private readonly int canvasWidth;

    /// <summary>Creates an edit from the tiles copied before a layer was changed.</summary>
    internal RasterLayerEdit(RasterStudioLayer layer, IReadOnlyList<RasterTile> tiles, int canvasWidth)
    {
        Layer = layer;
        this.tiles = tiles;
        this.canvasWidth = canvasWidth;
        Bytes = tiles.Sum(tile => (long)tile.Pixels.Length);
        Region = tiles.Select(tile => tile.Bounds).Aggregate(RasterGeometry.Union);
    }

    /// <summary>Gets the layer the edit belongs to.</summary>
    internal RasterStudioLayer Layer { get; }

    /// <summary>Gets the memory the saved tiles occupy.</summary>
    internal long Bytes { get; }

    /// <summary>Gets the smallest canvas area that contains every saved tile.</summary>
    internal Int32Rect Region { get; }

    /// <summary>Exchanges the saved pixels with the layer's pixels, so the same edit then restores the other state.</summary>
    internal void Exchange()
    {
        Span<byte> line = stackalloc byte[RasterEditRecorder.TileSize * 4];
        foreach (var (bounds, pixels) in tiles)
        {
            var length = bounds.Width * 4;
            for (var row = 0; row < bounds.Height; row++)
            {
                var kept = pixels.AsSpan(row * length, length);
                var current = Layer.Pixels.AsSpan(((bounds.Y + row) * canvasWidth + bounds.X) * 4, length);
                current.CopyTo(line);
                kept.CopyTo(current);
                line[..length].CopyTo(kept);
            }
        }
    }
}

/// <summary>Keeps the undo and redo steps of a painting within a count and memory budget.</summary>
internal sealed class RasterStudioHistory
{
    /// <summary>The largest number of steps that can be undone.</summary>
    internal const int MaximumEntries = 50;

    /// <summary>The memory the undo and redo steps may occupy together.</summary>
    internal const long MaximumBytes = 256L * 1024 * 1024;

    private readonly LinkedList<RasterLayerEdit> undo = [];
    private readonly LinkedList<RasterLayerEdit> redo = [];

    /// <summary>Gets whether an earlier state can be restored.</summary>
    internal bool CanUndo => undo.Count != 0;

    /// <summary>Gets whether an undone state can be restored.</summary>
    internal bool CanRedo => redo.Count != 0;

    /// <summary>Adds a finished edit, discards the redo steps, and drops the oldest steps that no longer fit.</summary>
    internal void Record(RasterLayerEdit edit)
    {
        redo.Clear();
        undo.AddLast(edit);
        while (undo.Count > 1 && (undo.Count > MaximumEntries || undo.Sum(entry => entry.Bytes) > MaximumBytes))
        {
            undo.RemoveFirst();
        }
    }

    /// <summary>Discards the redo steps after a change that they no longer follow from.</summary>
    internal void ClearRedo() => redo.Clear();

    /// <summary>Restores the state before the latest edit.</summary>
    internal RasterStudioChange? Undo() => Move(undo, redo);

    /// <summary>Restores the state after the latest undone edit.</summary>
    internal RasterStudioChange? Redo() => Move(redo, undo);

    /// <summary>Drops every step that belongs to a removed layer.</summary>
    internal void Forget(RasterStudioLayer layer)
    {
        foreach (var list in new[] { undo, redo })
        {
            for (var node = list.First; node is not null;)
            {
                var next = node.Next;
                if (node.Value.Layer == layer)
                {
                    list.Remove(node);
                }

                node = next;
            }
        }
    }

    /// <summary>Applies the newest step of one list and moves it to the other.</summary>
    private static RasterStudioChange? Move(LinkedList<RasterLayerEdit> source, LinkedList<RasterLayerEdit> destination)
    {
        if (source.Last is not { Value: var edit })
        {
            return null;
        }

        source.RemoveLast();
        edit.Exchange();
        destination.AddLast(edit);
        return new RasterStudioChange(edit.Layer, edit.Region);
    }
}

/// <summary>Provides the rectangle arithmetic shared by painting, history, and display.</summary>
internal static class RasterGeometry
{
    /// <summary>Returns the smallest rectangle containing both rectangles; an empty rectangle contributes nothing.</summary>
    internal static Int32Rect Union(Int32Rect first, Int32Rect second)
    {
        if (first.IsEmpty)
        {
            return second;
        }

        if (second.IsEmpty)
        {
            return first;
        }

        var left = Math.Min(first.X, second.X);
        var top = Math.Min(first.Y, second.Y);
        var right = Math.Max(first.X + first.Width, second.X + second.Width);
        var bottom = Math.Max(first.Y + first.Height, second.Y + second.Height);
        return new Int32Rect(left, top, right - left, bottom - top);
    }
}
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace Briareus.Tools.ImageStudio;

/// <summary>Holds the state and the behavior of the Paint &amp; Filters workspace, independent of its screen.</summary>
/// <remarks>
/// The screen binds its fields to the public properties, forwards pointer and button input to the methods, and
/// redraws when <see cref="CanvasChanged"/> or <see cref="DocumentReplaced"/> is raised. Questions to the user go
/// through <see cref="IPaintWorkspaceDialogs"/>, so every rule here can be tested without a window.
/// Properties are public only because data binding requires it; the type itself is internal.
/// </remarks>
internal sealed class PaintWorkspaceViewModel : INotifyPropertyChanged
{
    /// <summary>The number of recently used colors that are kept.</summary>
    internal const int MaximumRecentColors = 8;

    private readonly IPaintWorkspaceDialogs dialogs;
    private RasterStudioDocument document;
    private RasterStudioLayer selectedLayer;
    private IReadOnlyList<RasterStudioLayer> layers = [];
    private string canvasWidthText = "640";
    private string canvasHeightText = "480";
    private string exportQualityText = "90";
    private string filterStrengthText = "20";
    private string brushColorText = "#60C9B6";
    private PaintTool tool;
    private double brushSize = 20;
    private double brushOpacity = 1;
    private int filterIndex;
    private double zoom = 1;
    private bool fitToWindow = true;
    private double viewportWidth;
    private double viewportHeight;
    private bool busy;
    private bool dirty;
    private bool strokeActive;
    private bool strokeChanged;
    private Point lastPoint;

    /// <summary>Creates the workspace with a transparent 640 × 480 canvas.</summary>
    /// <param name="dialogs">The way to ask the user for confirmation and file locations.</param>
    internal PaintWorkspaceViewModel(IPaintWorkspaceDialogs dialogs)
    {
        this.dialogs = dialogs;
        document = RasterStudioDocument.Create(640, 480);
        selectedLayer = document.Layers[0];
        layers = [selectedLayer];
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Occurs when there is an outcome to show and announce.</summary>
    internal event Action<PaintStatus>? StatusChanged;

    /// <summary>Occurs when an area of the visible painting changed and must be redrawn.</summary>
    internal event Action<Int32Rect>? CanvasChanged;

    /// <summary>Occurs when a different painting, possibly of a different size, became the current one.</summary>
    internal event Action? DocumentReplaced;

    /// <summary>Gets the current painting.</summary>
    internal RasterStudioDocument Document => document;

    /// <summary>Gets the background work in progress, or null, so the host can wait for it before closing.</summary>
    internal Task? PendingWork { get; private set; }

    /// <summary>Gets the built-in color palette.</summary>
    public IReadOnlyList<PaintSwatch> Palette => PaintColors.Palette;

    /// <summary>Gets the colors most recently painted with, newest first.</summary>
    public ObservableCollection<PaintSwatch> RecentColors { get; } = [];

    /// <summary>Gets or sets the width typed for the next new canvas.</summary>
    public string CanvasWidthText { get => canvasWidthText; set => Set(ref canvasWidthText, value); }

    /// <summary>Gets or sets the height typed for the next new canvas.</summary>
    public string CanvasHeightText { get => canvasHeightText; set => Set(ref canvasHeightText, value); }

    /// <summary>Gets or sets the JPEG quality text, which is only read when a JPEG is exported.</summary>
    public string ExportQualityText { get => exportQualityText; set => Set(ref exportQualityText, value); }

    /// <summary>Gets or sets the brightness percentage text, which is only read by the Brightness filter.</summary>
    public string FilterStrengthText { get => filterStrengthText; set => Set(ref filterStrengthText, value); }

    /// <summary>Gets or sets the position of the selected filter in <see cref="RasterStudioFilter"/>.</summary>
    public int FilterIndex { get => filterIndex; set => Set(ref filterIndex, value); }

    /// <summary>Gets or sets what dragging on the canvas does.</summary>
    internal PaintTool Tool
    {
        get => tool;
        set
        {
            if (Set(ref tool, value))
            {
                Raise(nameof(ToolIndex));
                Raise(nameof(UsesBrushSize));
            }
        }
    }

    /// <summary>Gets or sets the position of the selected tool in <see cref="PaintTool"/>, for the tool selector.</summary>
    public int ToolIndex { get => (int)tool; set => Tool = (PaintTool)Math.Clamp(value, 0, (int)PaintTool.Eyedropper); }

    /// <summary>Gets whether the selected tool uses the brush size.</summary>
    public bool UsesBrushSize => tool is PaintTool.Brush or PaintTool.Eraser;

    /// <summary>Gets or sets the brush color as hex text or a color name.</summary>
    public string BrushColorText
    {
        get => brushColorText;
        set
        {
            if (Set(ref brushColorText, value))
            {
                Raise(nameof(BrushColorPreview));
            }
        }
    }

    /// <summary>Gets a fill that shows the brush color, or nothing while the color text is not valid.</summary>
    public Brush BrushColorPreview
    {
        get
        {
            try
            {
                return PaintColors.Freeze(new SolidColorBrush(StudioSvg.ReadColor(brushColorText)));
            }
            catch (FormatException)
            {
                return Brushes.Transparent;
            }
        }
    }

    /// <summary>Gets or sets the brush diameter in pixels.</summary>
    public double BrushSize
    {
        get => brushSize;
        set
        {
            if (Set(ref brushSize, Math.Clamp(Math.Round(value), BrushSettings.MinimumSize, BrushSettings.MaximumSize)))
            {
                Raise(nameof(BrushSizeText));
            }
        }
    }

    /// <summary>Gets the brush diameter as text.</summary>
    public string BrushSizeText => string.Create(CultureInfo.InvariantCulture, $"{brushSize:0} px");

    /// <summary>Gets or sets the opacity of a whole stroke from 0.05 to 1.</summary>
    public double BrushOpacity
    {
        get => brushOpacity;
        set
        {
            if (Set(ref brushOpacity, Math.Clamp(value, 0.05, 1)))
            {
                Raise(nameof(BrushOpacityText));
            }
        }
    }

    /// <summary>Gets the stroke opacity as a percentage.</summary>
    public string BrushOpacityText => string.Create(CultureInfo.InvariantCulture, $"{brushOpacity * 100:0}%");

    /// <summary>Gets the layers from top to bottom, the order in which they are listed.</summary>
    public IReadOnlyList<RasterStudioLayer> Layers => layers;

    /// <summary>Gets or sets the layer that painting and filters apply to. Clearing the selection is ignored.</summary>
    public RasterStudioLayer? SelectedLayer
    {
        get => selectedLayer;
        set
        {
            if (busy || value is null || ReferenceEquals(value, selectedLayer) || !document.Layers.Contains(value))
            {
                return;
            }

            EndStroke();
            selectedLayer = value;
            Raise();
            Raise(nameof(LayerVisible));
            Raise(nameof(LayerOpacityPercent));
        }
    }

    /// <summary>Gets or sets whether the selected layer is shown.</summary>
    public bool LayerVisible
    {
        get => selectedLayer.Visible;
        set
        {
            if (!busy && selectedLayer.Visible != value)
            {
                selectedLayer.Visible = value;
                Raise();
                MarkWholeCanvasChanged();
            }
        }
    }

    /// <summary>Gets or sets the selected layer's opacity from 0 to 100.</summary>
    public double LayerOpacityPercent
    {
        get => Math.Round(selectedLayer.Opacity / 255d * 100);
        set
        {
            var opacity = (byte)Math.Round(Math.Clamp(value, 0, 100) / 100 * 255);
            if (!busy && selectedLayer.Opacity != opacity)
            {
                selectedLayer.Opacity = opacity;
                Raise();
                MarkWholeCanvasChanged();
            }
        }
    }

    /// <summary>Gets the canvas size as text.</summary>
    public string DimensionsText => $"{document.Width:N0} × {document.Height:N0} px";

    /// <summary>Gets whether a stroke or filter can be undone.</summary>
    public bool CanUndo => document.CanUndo;

    /// <summary>Gets whether an undone stroke or filter can be restored.</summary>
    public bool CanRedo => document.CanRedo;

    /// <summary>Gets whether background work is using the painting, during which it must not be edited.</summary>
    public bool IsBusy
    {
        get => busy;
        private set
        {
            if (Set(ref busy, value))
            {
                Raise(nameof(IsIdle));
            }
        }
    }

    /// <summary>Gets whether the painting can be edited.</summary>
    public bool IsIdle => !busy;

    /// <summary>Gets whether the painting has edits that have not been exported.</summary>
    public bool IsDirty { get => dirty; private set => Set(ref dirty, value); }

    /// <summary>Gets the number of screen pixels that show one image pixel.</summary>
    public double Zoom
    {
        get => zoom;
        private set
        {
            if (Set(ref zoom, PaintZoom.Clamp(value)))
            {
                Raise(nameof(ZoomText));
                Raise(nameof(ShowsPixelGrid));
            }
        }
    }

    /// <summary>Gets the zoom as a percentage.</summary>
    public string ZoomText => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(zoom * 100):0}%");

    /// <summary>Gets whether the zoom follows the size of the viewport so the whole canvas stays visible.</summary>
    public bool IsFitToWindow { get => fitToWindow; private set => Set(ref fitToWindow, value); }

    /// <summary>Gets whether the zoom is high enough to draw a grid between image pixels.</summary>
    public bool ShowsPixelGrid => zoom >= PaintZoom.PixelGridFrom;

    /// <summary>Replaces the painting with a transparent canvas of the typed size, after confirming lost edits.</summary>
    internal void NewCanvas() => Run(() =>
    {
        var width = ImageStudioErrors.ReadInteger(CanvasWidthText, "Canvas width", 1, ImageStudioImaging.MaximumDimension);
        var height = ImageStudioErrors.ReadInteger(CanvasHeightText, "Canvas height", 1, ImageStudioImaging.MaximumDimension);
        ImageStudioImaging.ValidateSize(width, height, RasterStudioDocument.MaximumPaintPixels);
        if (!busy && ConfirmReplace())
        {
            Install(RasterStudioDocument.Create(width, height));
            Report($"Created a transparent {width:N0} × {height:N0} canvas.");
        }
    });

    /// <summary>Replaces the painting with an image the user chooses, after confirming lost edits.</summary>
    internal async Task OpenImageAsync()
    {
        if (busy || !ConfirmReplace() || dialogs.ChooseImageToOpen() is not { } path)
        {
            return;
        }

        await RunWorkAsync(async () =>
        {
            var raster = await Task.Run(() => ImageStudioImaging.Load(path, RasterStudioDocument.MaximumPaintPixels));
            Install(new RasterStudioDocument(raster));
            Report($"Opened {Path.GetFileName(path)} at {raster.Width:N0} × {raster.Height:N0} pixels.");
        });
    }

    /// <summary>Saves the visible layers to a file the user chooses; the typed extension decides the format.</summary>
    /// <remarks>The JPEG quality is read only when the chosen format is JPEG, so it cannot block another format.</remarks>
    internal async Task ExportAsync()
    {
        if (busy || dialogs.ChooseExportTarget() is not { } target)
        {
            return;
        }

        await RunWorkAsync(async () =>
        {
            var format = ImageStudioImaging.FormatForPath(target.Path, target.SelectedFormat);
            var quality = format == StudioImageFormat.Jpeg ? ImageStudioErrors.ReadInteger(ExportQualityText, "JPEG quality", 1, 100) : 100;
            var painting = document;
            await Task.Run(() => ImageStudioImaging.WriteAtomically(target.Path, overwrite: true,
                stream => ImageStudioImaging.Encode(painting.Composite(), format, quality, stream)));
            IsDirty = false;
            var description = format == StudioImageFormat.Jpeg ? $"JPEG at quality {quality}" : format.ToString().ToUpperInvariant();
            Report($"Saved {Path.GetFileName(target.Path)} as {description}.");
        });
    }

    /// <summary>Returns a flattened copy of the visible layers, for another workspace to use.</summary>
    internal StudioRaster Flatten() => document.Composite();

    /// <summary>Adds a transparent layer above the others and selects it.</summary>
    internal void AddLayer() => Run(() =>
    {
        if (busy)
        {
            return;
        }

        var layer = document.AddLayer();
        RefreshLayers(layer);
        IsDirty = true;
        RaiseHistory();
        Report($"Added {layer.Name}.");
    });

    /// <summary>Removes the selected layer after the user confirms.</summary>
    internal void RemoveLayer() => Run(() =>
    {
        if (busy)
        {
            return;
        }

        var layer = selectedLayer;
        if (document.Layers.Count == 1)
        {
            Report("Keep at least one layer in the painting.", PaintStatusKind.Error);
            return;
        }

        if (!dialogs.Confirm($"Remove the layer {layer.Name}?", "Remove layer"))
        {
            return;
        }

        document.RemoveLayer(layer);
        RefreshLayers(document.Layers[^1]);
        MarkWholeCanvasChanged();
        RaiseHistory();
        Report($"Removed {layer.Name}.");
    });

    /// <summary>Applies the selected filter to the selected layer in the background.</summary>
    internal Task ApplyFilterAsync() => RunWorkAsync(async () =>
    {
        var filter = (RasterStudioFilter)FilterIndex;
        if (!Enum.IsDefined(filter))
        {
            throw new ArgumentException("Select a filter before applying it.");
        }

        var strength = filter == RasterStudioFilter.Brightness
            ? ImageStudioErrors.ReadInteger(FilterStrengthText, "Brightness", -100, 100)
            : 0;
        var painting = document;
        var layer = selectedLayer;
        await Task.Run(() => painting.ApplyFilter(layer, filter, strength));
        MarkWholeCanvasChanged();
        RaiseHistory();
        Report("Filter applied to the selected layer.");
    });

    /// <summary>Restores the painting to how it was before the latest stroke or filter.</summary>
    internal void Undo() => ApplyHistory(redo: false);

    /// <summary>Restores the latest undone stroke or filter.</summary>
    internal void Redo() => ApplyHistory(redo: true);

    /// <summary>Handles the pointer going down on the canvas: starts a stroke, or picks a color.</summary>
    /// <param name="point">The pointer position in canvas pixels.</param>
    /// <param name="pickColor">Whether to pick a color whatever the selected tool is.</param>
    /// <returns>True when a stroke started and further pointer movement should be forwarded.</returns>
    internal bool BeginStroke(Point point, bool pickColor = false)
    {
        if (busy || !double.IsFinite(point.X) || !double.IsFinite(point.Y) ||
            point.X < 0 || point.Y < 0 || point.X >= document.Width || point.Y >= document.Height)
        {
            return false;
        }

        if (pickColor || tool == PaintTool.Eyedropper)
        {
            PickColor(point);
            return false;
        }

        if (!selectedLayer.Visible || selectedLayer.Opacity == 0)
        {
            Report("Show the selected layer and raise its opacity before painting.", PaintStatusKind.Error);
            return false;
        }

        Run(() =>
        {
            var erase = tool == PaintTool.Eraser;
            var color = erase ? Colors.Transparent : StudioSvg.ReadColor(BrushColorText);
            document.BeginStroke(selectedLayer, new BrushSettings(tool == PaintTool.Pencil ? 1 : BrushSize, color, BrushOpacity, erase,
                PixelAligned: tool == PaintTool.Pencil));
            strokeActive = true;
            strokeChanged = false;
            lastPoint = Align(point);
            if (!erase)
            {
                Remember(color);
            }

            Paint(lastPoint);
        });
        return strokeActive;
    }

    /// <summary>Extends the current stroke to the pointer position. Does nothing when no stroke is active.</summary>
    internal void ContinueStroke(Point point)
    {
        if (strokeActive)
        {
            Paint(Align(point));
        }
    }

    /// <summary>Finishes the current stroke as one undo step. Does nothing when no stroke is active.</summary>
    internal void EndStroke()
    {
        if (!strokeActive)
        {
            return;
        }

        strokeActive = false;
        document.EndStroke();
        RaiseHistory();
        Report(strokeChanged ? "Stroke applied." : "No pixels changed.");
    }

    /// <summary>Copies the visible color at a canvas position into the brush color.</summary>
    internal void PickColor(Point point)
    {
        if (point.X < 0 || point.Y < 0 || point.X >= document.Width || point.Y >= document.Height)
        {
            return;
        }

        var color = document.SampleColor((int)point.X, (int)point.Y);
        if (color.A == 0)
        {
            Report("That pixel is transparent, so the brush color was not changed.", PaintStatusKind.Warning);
            return;
        }

        BrushColorText = PaintColors.ToHex(color);
        Report($"Picked {BrushColorText} from the painting.");
    }

    /// <summary>Makes a palette or recent color the brush color.</summary>
    internal void UseColor(PaintSwatch swatch)
    {
        BrushColorText = swatch.Hex;
        Report($"Brush color set to {swatch.Label}.");
    }

    /// <summary>Makes the brush one step larger or smaller; the step grows with the size.</summary>
    internal void StepBrushSize(bool larger)
    {
        var step = brushSize < 10 ? 1 : brushSize < 100 ? 5 : 10;
        BrushSize += larger ? step : -step;
    }

    /// <summary>Zooms in to the next level and stops following the viewport size.</summary>
    internal void ZoomIn() => SetZoom(PaintZoom.Next(zoom));

    /// <summary>Zooms out to the previous level and stops following the viewport size.</summary>
    internal void ZoomOut() => SetZoom(PaintZoom.Previous(zoom));

    /// <summary>Shows one image pixel on one screen pixel.</summary>
    internal void ZoomToActualSize() => SetZoom(1);

    /// <summary>Sets a specific zoom and stops following the viewport size.</summary>
    internal void SetZoom(double value)
    {
        IsFitToWindow = false;
        Zoom = value;
    }

    /// <summary>Shows the whole canvas and keeps it fitted when the viewport is resized.</summary>
    internal void FitToWindow()
    {
        IsFitToWindow = true;
        ApplyFit();
    }

    /// <summary>Tells the workspace how many screen pixels are available to show the canvas.</summary>
    internal void SetViewport(double width, double height)
    {
        viewportWidth = width;
        viewportHeight = height;
        ApplyFit();
    }

    /// <summary>Recomputes the zoom when it follows the viewport.</summary>
    private void ApplyFit()
    {
        if (fitToWindow && viewportWidth > 0 && viewportHeight > 0)
        {
            Zoom = PaintZoom.Fit(document.Width, document.Height, viewportWidth, viewportHeight);
        }
    }

    /// <summary>Moves a pencil point to the center of its pixel so the line is one crisp pixel wide.</summary>
    private Point Align(Point point) => tool == PaintTool.Pencil
        ? new Point(Math.Floor(point.X) + 0.5, Math.Floor(point.Y) + 0.5)
        : point;

    /// <summary>Paints from the last stroke position to a new one and reports the changed area.</summary>
    private void Paint(Point point)
    {
        var area = document.DrawStroke(lastPoint, point);
        lastPoint = point;
        if (!area.IsEmpty)
        {
            strokeChanged = true;
            IsDirty = true;
            CanvasChanged?.Invoke(area);
        }
    }

    /// <summary>Puts a color at the front of the recent colors, without duplicates.</summary>
    private void Remember(Color color)
    {
        if (RecentColors.FirstOrDefault(swatch => swatch.Color == color) is { } existing)
        {
            RecentColors.Remove(existing);
        }

        RecentColors.Insert(0, new PaintSwatch("Recent color", color));
        while (RecentColors.Count > MaximumRecentColors)
        {
            RecentColors.RemoveAt(RecentColors.Count - 1);
        }
    }

    /// <summary>Applies one undo or redo step, selects the layer it changed, and redraws the changed area.</summary>
    private void ApplyHistory(bool redo)
    {
        if (busy)
        {
            return;
        }

        EndStroke();
        if ((redo ? document.Redo() : document.Undo()) is not { } change)
        {
            return;
        }

        SelectedLayer = change.Layer;
        IsDirty = true;
        CanvasChanged?.Invoke(change.Region);
        RaiseHistory();
        Report(redo ? "Edit restored." : "Edit undone.");
    }

    /// <summary>Makes a painting the current one, selects its bottom layer, and shows all of it.</summary>
    private void Install(RasterStudioDocument painting)
    {
        EndStroke();
        document = painting;
        CanvasWidthText = painting.Width.ToString(CultureInfo.InvariantCulture);
        CanvasHeightText = painting.Height.ToString(CultureInfo.InvariantCulture);
        IsDirty = false;
        RefreshLayers(painting.Layers[0]);
        Raise(nameof(DimensionsText));
        RaiseHistory();
        IsFitToWindow = true;
        ApplyFit();
        DocumentReplaced?.Invoke();
    }

    /// <summary>Rebuilds the top-to-bottom layer list and selects a layer.</summary>
    private void RefreshLayers(RasterStudioLayer selection)
    {
        layers = document.Layers.Reverse().ToArray();
        selectedLayer = selection;
        Raise(nameof(Layers));
        Raise(nameof(SelectedLayer));
        Raise(nameof(LayerVisible));
        Raise(nameof(LayerOpacityPercent));
    }

    /// <summary>Records an unexported change that affects the whole visible painting.</summary>
    private void MarkWholeCanvasChanged()
    {
        IsDirty = true;
        CanvasChanged?.Invoke(new Int32Rect(0, 0, document.Width, document.Height));
    }

    /// <summary>Announces that the undo and redo availability may have changed.</summary>
    private void RaiseHistory()
    {
        Raise(nameof(CanUndo));
        Raise(nameof(CanRedo));
    }

    /// <summary>Asks before replacing a painting that has edits which were not exported.</summary>
    private bool ConfirmReplace() => !dirty ||
        dialogs.Confirm("Replace the current painting? It has edits that have not been exported.", "Replace painting");

    /// <summary>Runs an action and reports an expected failure as a status instead of losing work.</summary>
    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (ImageStudioErrors.IsExpected(error))
        {
            Report(error.Message, PaintStatusKind.Error);
        }
    }

    /// <summary>Runs background work on the painting while editing is blocked, and reports an expected failure.</summary>
    private async Task RunWorkAsync(Func<Task> operation)
    {
        if (busy)
        {
            return;
        }

        EndStroke();
        IsBusy = true;
        Report("Processing the image…");
        try
        {
            PendingWork = operation();
            await PendingWork;
        }
        catch (Exception error) when (ImageStudioErrors.IsExpected(error))
        {
            Report(error.Message, PaintStatusKind.Error);
        }
        finally
        {
            PendingWork = null;
            IsBusy = false;
        }
    }

    /// <summary>Raises a status message.</summary>
    private void Report(string message, PaintStatusKind kind = PaintStatusKind.Information) =>
        StatusChanged?.Invoke(new PaintStatus(message, kind));

    /// <summary>Stores a property value and announces the change; returns whether the value changed.</summary>
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(property);
        return true;
    }

    /// <summary>Announces that a property changed.</summary>
    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
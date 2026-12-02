using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;
using Microsoft.Win32;
using Briareus.Contracts;

namespace Briareus.Tools.ImageStudio;

/// <summary>Provides the four Image Studio workspaces and coordinates the raster canvas.</summary>
public partial class ImageStudioView : UserControl, IWorkspaceShutdown
{
    private const string RasterInput = "Raster images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.wdp|All files|*.*";
    private const string RasterOutput = "PNG image|*.png|JPEG image|*.jpg|BMP image|*.bmp|TIFF image|*.tiff|GIF image|*.gif";
    private readonly DispatcherTimer paintTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private RasterStudioDocument? painting;
    private ActiveStroke? stroke;
    private bool rasterDirty;
    private bool filterBusy;
    private bool synchronizingLayer;
    private bool refreshPaint;
    private bool svgDirty;
    private bool discardConfirmedForClose;
    private Window? shell;
    private Task? rasterWork;

    /// <summary>Starts with a transparent canvas and an editable sample SVG.</summary>
    public ImageStudioView()
    {
        InitializeComponent();
        paintTimer.Tick += OnPaintTimer;
        SetPainting(RasterStudioDocument.Create(640, 480));
        LoadSvgSource(StudioSvg.Example);
        RefreshSvg();
        UpdateBatchQueue();
        SetStatus("The canvas is ready. Choose a workspace or open an image.");
    }

    /// <summary>Gets the active painting layer selected in the layers list.</summary>
    private RasterStudioLayer? SelectedLayer => LayerList.SelectedItem as RasterStudioLayer;

    /// <inheritdoc />
    public bool RequiresShutdown => batchWork is not null || rasterWork is not null;

    /// <inheritdoc />
    public async Task ShutdownAsync()
    {
        var pendingBatch = batchWork;
        var pendingRaster = rasterWork;
        if (batchOperation is { } cancellation)
        {
            await cancellation.CancelAsync();
        }

        await Task.WhenAll(pendingBatch ?? Task.CompletedTask, pendingRaster ?? Task.CompletedTask);
    }

    /// <summary>Observes the main window so unsaved work can be confirmed before the program exits.</summary>
    private void OnWorkspaceLoaded(object sender, RoutedEventArgs args)
    {
        if (shell is null && Window.GetWindow(this) is { } owner)
        {
            shell = owner;
            owner.Closing += OnShellClosing;
            owner.Closed += OnShellClosed;
        }
    }

    /// <summary>Protects an unexported painting and unsaved SVG source from an accidental application close.</summary>
    private void OnShellClosing(object? sender, CancelEventArgs args)
    {
        if (args.Cancel || discardConfirmedForClose || !rasterDirty && !svgDirty)
        {
            return;
        }

        var unsaved = (rasterDirty, svgDirty) switch
        {
            (true, true) => "the painting that has not been exported and the SVG source that has not been saved",
            (true, false) => "the painting that has not been exported",
            _ => "the SVG source that has not been saved"
        };

        discardConfirmedForClose = Ask($"Discard {unsaved} and close Briareus?", "Image Studio") == MessageBoxResult.Yes;
        args.Cancel = !discardConfirmedForClose;
    }

    /// <summary>Releases the main window subscriptions after an accepted close.</summary>
    private void OnShellClosed(object? sender, EventArgs args)
    {
        if (shell is not null)
        {
            shell.Closing -= OnShellClosing;
            shell.Closed -= OnShellClosed;
        }
    }

    /// <summary>Creates a new canvas using the dimensions entered in the toolbar.</summary>
    private void OnNewCanvas(object sender, RoutedEventArgs args) => RunAction(() =>
    {
        var width = ReadInteger(CanvasWidth.Text, "Canvas width", 1, ImageStudioImaging.MaximumDimension);
        var height = ReadInteger(CanvasHeight.Text, "Canvas height", 1, ImageStudioImaging.MaximumDimension);
        ImageStudioImaging.ValidateSize(width, height, RasterStudioDocument.MaximumPaintPixels);
        if (ConfirmReplaceRaster())
        {
            SetPainting(RasterStudioDocument.Create(width, height));
            SetStatus($"Created a transparent {width:N0} × {height:N0} canvas.");
        }
    });

    /// <summary>Loads a raster image into a new background layer.</summary>
    private async void OnOpenRaster(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFileDialog { Filter = RasterInput, CheckFileExists = true, Title = "Open an image" };
        if (!ConfirmReplaceRaster() || ShowDialog(picker) != true)
        {
            return;
        }

        await RunPaintWorkAsync(async () =>
        {
            var path = picker.FileName;
            var raster = await Task.Run(() => ImageStudioImaging.Load(path, RasterStudioDocument.MaximumPaintPixels));
            SetPainting(new RasterStudioDocument(raster));
            SetStatus($"Opened {Path.GetFileName(path)}.");
        });
    }

    /// <summary>Exports the visible paint composite in one of the supported raster formats.</summary>
    private async void OnExportRaster(object sender, RoutedEventArgs args)
    {
        if (painting is not { } document)
        {
            return;
        }

        int quality;
        try
        {
            quality = ReadInteger(ExportQuality.Text, "JPEG quality", 1, 100);
        }
        catch (FormatException error)
        {
            SetStatus(error.Message, error: true);
            return;
        }

        var picker = new SaveFileDialog { Filter = RasterOutput, FileName = "painting.png", AddExtension = true, OverwritePrompt = true };
        if (ShowDialog(picker) != true)
        {
            return;
        }

        // The name the user typed decides the format; the selected filter only applies to an unrecognized extension.
        var format = ImageStudioImaging.FormatForPath(picker.FileName, (StudioImageFormat)(picker.FilterIndex - 1));
        await RunPaintWorkAsync(async () =>
        {
            await Task.Run(() =>
            {
                var composite = document.Composite();
                ImageStudioImaging.WriteAtomically(picker.FileName, overwrite: true,
                    stream => ImageStudioImaging.Encode(composite, format, quality, stream));
            });
            rasterDirty = false;
            SetStatus($"Saved {Path.GetFileName(picker.FileName)} as {DescribeFormat(format, quality)}.");
        });
    }

    /// <summary>Names an output format for the status line, with the quality where it applies.</summary>
    private static string DescribeFormat(StudioImageFormat format, int quality) => format switch
    {
        StudioImageFormat.Jpeg => $"JPEG at quality {quality}",
        _ => format.ToString().ToUpperInvariant()
    };

    /// <summary>Opens the visible painting in the icon workspace.</summary>
    private void OnRasterToIcon(object sender, RoutedEventArgs args) => RunAction(() =>
    {
        if (painting is { } document)
        {
            SetIconMaster(document.Composite(), "Current painting");
            IconTab.IsSelected = true;
        }
    });

    /// <summary>Creates a transparent layer for independent paint edits.</summary>
    private void OnAddLayer(object sender, RoutedEventArgs args) => RunAction(() =>
    {
        if (painting is { } document)
        {
            var layer = document.AddLayer();
            UpdateLayers(layer);
            rasterDirty = true;
            UpdateHistory();
            SetStatus($"Added {layer.Name}.");
        }
    });

    /// <summary>Removes the selected layer after confirming the action.</summary>
    private void OnRemoveLayer(object sender, RoutedEventArgs args) => RunAction(() =>
    {
        if (painting is not { } document || SelectedLayer is not { } layer)
        {
            return;
        }

        if (document.Layers.Count == 1)
        {
            SetStatus("Keep at least one layer in the painting.", error: true);
            return;
        }

        if (Ask($"Remove the layer {layer.Name}?", "Remove layer") != MessageBoxResult.Yes)
        {
            return;
        }

        document.RemoveLayer(layer);
        rasterDirty = true;
        UpdateLayers(document.Layers[^1]);
        RefreshPainting();
        SetStatus($"Removed {layer.Name}.");
    });

    /// <summary>Loads the selected layer visibility and opacity into the controls.</summary>
    private void OnLayerChanged(object sender, SelectionChangedEventArgs args)
    {
        if (SelectedLayer is not { } layer)
        {
            return;
        }

        synchronizingLayer = true;
        LayerVisible.IsChecked = layer.Visible;
        LayerOpacity.Value = Math.Round(layer.Opacity / 255d * 100);
        synchronizingLayer = false;
    }

    /// <summary>Updates the visible composite when a layer setting changes.</summary>
    private void OnLayerDisplayChanged(object sender, RoutedEventArgs args)
    {
        if (synchronizingLayer || painting is null || SelectedLayer is not { } layer)
        {
            return;
        }

        layer.Visible = LayerVisible.IsChecked == true;
        layer.Opacity = (byte)Math.Round(LayerOpacity.Value / 100 * 255);
        rasterDirty = true;
        RefreshPainting();
    }

    /// <summary>Starts a stroke inside the displayed raster region.</summary>
    private void OnPaintDown(object sender, MouseButtonEventArgs args)
    {
        if (filterBusy || painting is not { } document || SelectedLayer is not { } layer ||
            ReadPaintPoint(args.GetPosition(PaintSurface), allowOutside: false) is not { } point)
        {
            return;
        }

        if (!layer.Visible || layer.Opacity == 0)
        {
            SetStatus("Show the selected layer and raise its opacity before painting.", error: true);
            return;
        }

        RunAction(() =>
        {
            var erase = BrushMode.SelectedIndex == 2;
            var color = erase ? Colors.Transparent : StudioSvg.ReadColor(BrushColor.Text);
            var radius = BrushMode.SelectedIndex == 1 ? 1 : BrushSize.Value;
            document.BeginEdit(layer);
            stroke = new ActiveStroke(layer, point, radius, color, BrushOpacity.Value, erase);
            PaintSurface.CaptureMouse();
            PaintTo(point);
            RefreshPainting();
            paintTimer.Start();
            args.Handled = true;
        });
    }

    /// <summary>Continues a captured stroke until the pointer is released.</summary>
    private void OnPaintMove(object sender, MouseEventArgs args)
    {
        if (stroke is not null && ReadPaintPoint(args.GetPosition(PaintSurface), allowOutside: true) is { } point)
        {
            PaintTo(point);
        }
    }

    /// <summary>Finishes the stroke and releases mouse capture.</summary>
    private void OnPaintUp(object sender, MouseButtonEventArgs args) => FinishStroke();

    /// <summary>Completes any active stroke if pointer capture ends elsewhere.</summary>
    private void OnLostPaintCapture(object sender, MouseEventArgs args) => FinishStroke();

    /// <summary>Updates the visible canvas at a bounded interval during drawing.</summary>
    private void OnPaintTimer(object? sender, EventArgs args)
    {
        if (refreshPaint)
        {
            RefreshPainting();
        }
    }

    /// <summary>Converts a viewport position to pixel coordinates for the uniform image stretch.</summary>
    private Point? ReadPaintPoint(Point pointer, bool allowOutside)
    {
        if (painting is not { } document || PaintSurface.ActualWidth <= 0 || PaintSurface.ActualHeight <= 0)
        {
            return null;
        }

        var scale = Math.Min(PaintSurface.ActualWidth / document.Width, PaintSurface.ActualHeight / document.Height);
        var x = (pointer.X - (PaintSurface.ActualWidth - document.Width * scale) / 2) / scale;
        var y = (pointer.Y - (PaintSurface.ActualHeight - document.Height * scale) / 2) / scale;
        if (!allowOutside && (x < 0 || x >= document.Width || y < 0 || y >= document.Height))
        {
            return null;
        }

        return new Point(Math.Clamp(x, 0, document.Width), Math.Clamp(y, 0, document.Height));
    }

    /// <summary>Writes the next paint segment and queues a preview refresh.</summary>
    private void PaintTo(Point point)
    {
        if (painting is { } document && stroke is { } active)
        {
            document.DrawSegment(active.Layer, active.Last, point, active.Size, active.Color, active.Opacity, active.Erase);
            stroke = active with { Last = point };
            refreshPaint = true;
            rasterDirty = true;
        }
    }

    /// <summary>Stops the refresh timer and renders the final stroke.</summary>
    private void FinishStroke()
    {
        if (stroke is null)
        {
            return;
        }

        stroke = null;
        paintTimer.Stop();
        if (PaintSurface.IsMouseCaptured)
        {
            PaintSurface.ReleaseMouseCapture();
        }

        RefreshPainting();
        SetStatus("Stroke applied.");
    }

    /// <summary>Runs an undoable filter on the selected layer.</summary>
    private async void OnApplyFilter(object sender, RoutedEventArgs args)
    {
        if (painting is not { } document || SelectedLayer is not { } layer)
        {
            return;
        }

        await RunPaintWorkAsync(async () =>
        {
            var filter = (RasterStudioFilter)FilterSelector.SelectedIndex;
            var strength = filter == RasterStudioFilter.Brightness ? ReadInteger(FilterStrength.Text, "Brightness", -100, 100) : 0;
            await Task.Run(() => document.ApplyFilter(layer, filter, strength));
            rasterDirty = true;
            RefreshPainting();
            SetStatus("Filter applied to the selected layer.");
        });
    }

    /// <summary>Restores the previous paint operation.</summary>
    private void OnUndo(object sender, RoutedEventArgs args) => ApplyHistory(redo: false);

    /// <summary>Restores a previously undone paint operation.</summary>
    private void OnRedo(object sender, RoutedEventArgs args) => ApplyHistory(redo: true);

    /// <summary>Restores one history item and selects the changed layer.</summary>
    private void ApplyHistory(bool redo)
    {
        if (filterBusy || painting is not { } document)
        {
            return;
        }

        FinishStroke();
        if ((redo ? document.Redo() : document.Undo()) is { } layer)
        {
            LayerList.SelectedItem = layer;
            rasterDirty = true;
            RefreshPainting();
            SetStatus(redo ? "Edit restored." : "Edit undone.");
        }
    }

    /// <summary>Routes canvas undo and redo shortcuts while leaving text boxes to handle their own history.</summary>
    private void OnWorkspaceKeyDown(object sender, KeyEventArgs args)
    {
        if (PaintTab.IsSelected && Keyboard.Modifiers == ModifierKeys.Control && args.OriginalSource is not TextBox &&
            args.Key is Key.Z or Key.Y)
        {
            ApplyHistory(args.Key == Key.Y);
            args.Handled = true;
        }
    }

    /// <summary>Installs a new painting and selects its first layer.</summary>
    private void SetPainting(RasterStudioDocument document)
    {
        FinishStroke();
        painting = document;
        CanvasWidth.Text = document.Width.ToString(CultureInfo.InvariantCulture);
        CanvasHeight.Text = document.Height.ToString(CultureInfo.InvariantCulture);
        rasterDirty = false;
        UpdateLayers(document.Layers[0]);
        RefreshPainting();
    }

    /// <summary>Refreshes the layer selector from top to bottom.</summary>
    private void UpdateLayers(RasterStudioLayer selection)
    {
        LayerList.ItemsSource = painting!.Layers.Reverse().ToArray();
        LayerList.SelectedItem = selection;
    }

    /// <summary>Updates the visible raster and the dimensions label.</summary>
    private void RefreshPainting()
    {
        if (painting is { } document)
        {
            PaintSurface.Source = document.Composite().ToBitmap();
            PaintDimensions.Text = $"{document.Width:N0} × {document.Height:N0} px";
            refreshPaint = false;
            UpdateHistory();
        }
    }

    /// <summary>Enables only the currently available history operations.</summary>
    private void UpdateHistory()
    {
        UndoButton.IsEnabled = painting?.CanUndo == true;
        RedoButton.IsEnabled = painting?.CanRedo == true;
    }

    /// <summary>Asks before replacing a painting with unexported edits.</summary>
    private bool ConfirmReplaceRaster() => !rasterDirty ||
        Ask("Replace the current painting? It has edits that have not been exported.", "Replace painting") == MessageBoxResult.Yes;

    /// <summary>Disables paint interactions during background work on the shared document.</summary>
    /// <remarks>
    /// The content of the tab is disabled, not the tab itself: a tab control hosts the selected tab's content
    /// outside the tab item, so disabling the item would leave every paint command usable.
    /// </remarks>
    private async Task RunPaintWorkAsync(Func<Task> operation)
    {
        if (filterBusy)
        {
            return;
        }

        FinishStroke();
        filterBusy = true;
        PaintContent.IsEnabled = false;
        SetStatus("Processing the image…");
        try
        {
            rasterWork = operation();
            await rasterWork;
        }
        catch (Exception error) when (IsWorkspaceError(error))
        {
            SetStatus(error.Message, error: true);
        }
        finally
        {
            PaintContent.IsEnabled = true;
            filterBusy = false;
            rasterWork = null;
        }
    }

    /// <summary>Shows a local interaction owned by the hosting window.</summary>
    private bool? ShowDialog(CommonDialog dialog) =>
        Window.GetWindow(this) is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog();

    /// <summary>Shows a confirmation with a safe default response.</summary>
    private MessageBoxResult Ask(string message, string heading) => Window.GetWindow(this) is { } owner
        ? MessageBox.Show(owner, message, heading, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
        : MessageBox.Show(message, heading, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);

    /// <summary>Runs an explicit workspace action and displays handled errors without losing work.</summary>
    private void RunAction(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (IsWorkspaceError(error))
        {
            SetStatus(error.Message, error: true);
        }
    }

    /// <summary>Recognizes expected malformed input, codec, and local filesystem errors.</summary>
    private static bool IsWorkspaceError(Exception error) => error is
        ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or
        FormatException or XmlException or NotSupportedException or COMException or DecoderFallbackException;

    /// <summary>Parses a required bounded integer using invariant decimal digits.</summary>
    private static int ReadInteger(string text, string name, int minimum, int maximum) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= minimum && value <= maximum
            ? value : throw new FormatException($"{name} must be an integer from {minimum:N0} to {maximum:N0}.");

    /// <summary>Displays useful status and announces it to assistive technology.</summary>
    private void SetStatus(string message, bool error = false) => ShowStatus(message, error ? "ErrorBrush" : "SecondaryTextBrush");

    /// <summary>Displays an outcome that succeeded but needs the user's attention.</summary>
    private void SetWarning(string message) => ShowStatus(message, "WarningBrush");

    /// <summary>Writes the status line in the given theme color and announces it to assistive technology.</summary>
    private void ShowStatus(string message, string brushKey)
    {
        Status.Text = message;
        Status.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        UIElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Stores the brush settings sampled at the beginning of an active stroke.</summary>
    private sealed record ActiveStroke(RasterStudioLayer Layer, Point Last, double Size, Color Color, double Opacity, bool Erase);
}

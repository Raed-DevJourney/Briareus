using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Briareus.Contracts;

namespace Briareus.Tools.ImageStudio;

/// <summary>Provides the four Image Studio workspaces and draws the paint canvas.</summary>
/// <remarks>
/// The Paint &amp; Filters workspace keeps its state and rules in <see cref="PaintWorkspaceViewModel"/>. This class
/// binds the fields to it, forwards input, shows its dialogs, and owns only what is purely visual: the display
/// bitmap, the zoomed size, and the pixel grid.
/// </remarks>
public partial class ImageStudioView : UserControl, IWorkspaceShutdown, IPaintWorkspaceDialogs
{
    private const string RasterInput = "Raster images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.wdp|All files|*.*";
    private const string RasterOutput = "PNG image|*.png|JPEG image|*.jpg|BMP image|*.bmp|TIFF image|*.tiff|GIF image|*.gif";
    private const int DrawBandPixels = 1_048_576;
    private readonly PaintWorkspaceViewModel paint;
    private WriteableBitmap? surface;
    private byte[] drawBuffer = [];
    private Int32Rect pendingArea = Int32Rect.Empty;
    private bool redrawQueued;
    private bool svgDirty;
    private Window? shell;

    /// <summary>Starts with a transparent canvas and an editable sample SVG.</summary>
    public ImageStudioView()
    {
        InitializeComponent();
        paint = new PaintWorkspaceViewModel(this);
        paint.StatusChanged += OnPaintStatus;
        paint.CanvasChanged += OnPaintCanvasChanged;
        paint.DocumentReplaced += OnPaintDocumentReplaced;
        paint.PropertyChanged += OnPaintPropertyChanged;
        PaintContent.DataContext = paint;
        OnPaintDocumentReplaced();
        LoadSvgSource(StudioSvg.Example);
        RefreshSvg();
        UpdateBatchQueue();
        SetStatus("The canvas is ready. Choose a workspace or open an image.");
    }

    /// <inheritdoc />
    public bool RequiresShutdown => batchWork is not null || paint.PendingWork is not null || iconWork is not null;

    /// <inheritdoc />
    public async Task ShutdownAsync()
    {
        var pending = new[] { batchWork, paint.PendingWork, iconWork }.OfType<Task>().ToArray();
        if (batchOperation is { } cancellation)
        {
            await cancellation.CancelAsync();
        }

        try
        {
            await Task.WhenAll(pending);
        }
        catch (Exception error) when (error is OperationCanceledException || IsWorkspaceError(error))
        {
            // Each operation already reported its own outcome; closing only needs them to have stopped.
        }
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

        ReportViewport();
    }

    /// <summary>Protects an unexported painting and unsaved SVG source from an accidental application close.</summary>
    /// <remarks>
    /// The answer is not remembered: when another tool cancels the same close, the work is still unsaved and the
    /// next attempt to close has to ask again.
    /// </remarks>
    private void OnShellClosing(object? sender, CancelEventArgs args)
    {
        if (!args.Cancel && DescribeUnsavedWork(paint.IsDirty, svgDirty) is { } unsaved)
        {
            args.Cancel = Ask($"Discard {unsaved} and close Briareus?", "Image Studio") != MessageBoxResult.Yes;
        }
    }

    /// <summary>Names the work that closing would lose, or returns null when nothing is unsaved.</summary>
    internal static string? DescribeUnsavedWork(bool paintingChanged, bool svgChanged) => (paintingChanged, svgChanged) switch
    {
        (true, true) => "the painting that has not been exported and the SVG source that has not been saved",
        (true, false) => "the painting that has not been exported",
        (false, true) => "the SVG source that has not been saved",
        _ => null
    };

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
    private void OnNewCanvas(object sender, RoutedEventArgs args) => paint.NewCanvas();

    /// <summary>Loads a raster image into a new background layer.</summary>
    private async void OnOpenRaster(object sender, RoutedEventArgs args) => await paint.OpenImageAsync();

    /// <summary>Exports the visible paint composite in one of the supported raster formats.</summary>
    private async void OnExportRaster(object sender, RoutedEventArgs args) => await paint.ExportAsync();

    /// <summary>Opens the visible painting in the icon workspace.</summary>
    private async void OnRasterToIcon(object sender, RoutedEventArgs args)
    {
        var flattened = paint.Flatten();
        if (await SetIconMasterAsync(() => flattened, "Current painting"))
        {
            IconTab.IsSelected = true;
        }
    }

    /// <summary>Creates a transparent layer for independent paint edits.</summary>
    private void OnAddLayer(object sender, RoutedEventArgs args) => paint.AddLayer();

    /// <summary>Removes the selected layer after confirming the action.</summary>
    private void OnRemoveLayer(object sender, RoutedEventArgs args) => paint.RemoveLayer();

    /// <summary>Runs an undoable filter on the selected layer.</summary>
    private async void OnApplyFilter(object sender, RoutedEventArgs args) => await paint.ApplyFilterAsync();

    /// <summary>Restores the previous paint operation.</summary>
    private void OnUndo(object sender, RoutedEventArgs args) => paint.Undo();

    /// <summary>Restores a previously undone paint operation.</summary>
    private void OnRedo(object sender, RoutedEventArgs args) => paint.Redo();

    /// <summary>Zooms the canvas out one level.</summary>
    private void OnZoomOut(object sender, RoutedEventArgs args) => paint.ZoomOut();

    /// <summary>Zooms the canvas in one level.</summary>
    private void OnZoomIn(object sender, RoutedEventArgs args) => paint.ZoomIn();

    /// <summary>Fits the whole canvas into the viewport.</summary>
    private void OnZoomFit(object sender, RoutedEventArgs args) => paint.FitToWindow();

    /// <summary>Shows one image pixel on one screen pixel.</summary>
    private void OnZoomActual(object sender, RoutedEventArgs args) => paint.ZoomToActualSize();

    /// <summary>Opens the palette under the color button.</summary>
    private void OnOpenColorPalette(object sender, RoutedEventArgs args) => ColorPalette.IsOpen = true;

    /// <summary>Moves keyboard focus into the palette and stops the button from reopening it on the closing click.</summary>
    private void OnColorPaletteOpened(object? sender, EventArgs args)
    {
        ColorPaletteButton.IsHitTestVisible = false;
        PaletteColors.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>Returns keyboard focus to the color button once the palette closes.</summary>
    private void OnColorPaletteClosed(object? sender, EventArgs args)
    {
        ColorPaletteButton.IsHitTestVisible = true;
        if (ColorPalette.IsKeyboardFocusWithin || Keyboard.FocusedElement is null)
        {
            ColorPaletteButton.Focus();
        }
    }

    /// <summary>Closes the palette when Esc is pressed inside it.</summary>
    private void OnColorPaletteKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape)
        {
            ColorPalette.IsOpen = false;
            ColorPaletteButton.Focus();
            args.Handled = true;
        }
    }

    /// <summary>Makes the clicked palette or recent color the brush color and closes the palette.</summary>
    private void OnSwatchChosen(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: PaintSwatch swatch })
        {
            paint.UseColor(swatch);
            ColorPalette.IsOpen = false;
            ColorPaletteButton.Focus();
        }
    }

    /// <summary>Starts a stroke, or picks a color when Alt is held or the color picker is selected.</summary>
    private void OnPaintDown(object sender, MouseButtonEventArgs args)
    {
        PaintSurface.Focus();
        if (paint.BeginStroke(ReadPaintPoint(args), Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
        {
            if (!PaintSurface.CaptureMouse())
            {
                FinishStroke();
            }
        }

        args.Handled = true;
    }

    /// <summary>Allows canvas focus without auto-scrolling the image and shifting the pixel under the pointer.</summary>
    private void OnPaintBringIntoView(object sender, RequestBringIntoViewEventArgs args) => args.Handled = true;

    /// <summary>Shows the pixel under the pointer and continues a captured stroke.</summary>
    private void OnPaintMove(object sender, MouseEventArgs args)
    {
        var point = ReadPaintPoint(args);
        PointerPosition.Text = string.Create(CultureInfo.InvariantCulture, $"X {Math.Floor(point.X):0}, Y {Math.Floor(point.Y):0}");
        if (args.LeftButton == MouseButtonState.Pressed && PaintSurface.IsMouseCaptured)
        {
            paint.ContinueStroke(point);
        }
        else
        {
            FinishStroke();
        }
    }

    /// <summary>Clears the pointer position when the pointer leaves the canvas.</summary>
    private void OnPaintLeave(object sender, MouseEventArgs args) => PointerPosition.Text = string.Empty;

    /// <summary>Finishes the stroke and releases mouse capture.</summary>
    private void OnPaintUp(object sender, MouseButtonEventArgs args) => FinishStroke();

    /// <summary>Completes any active stroke if pointer capture ends elsewhere.</summary>
    private void OnLostPaintCapture(object sender, MouseEventArgs args) => FinishStroke();

    /// <summary>Ends the stroke in the workspace and gives the pointer back.</summary>
    private void FinishStroke()
    {
        paint.EndStroke();
        if (PaintSurface.IsMouseCaptured)
        {
            PaintSurface.ReleaseMouseCapture();
        }
    }

    /// <summary>Converts the pointer position to canvas pixels; the image is stretched to the zoomed size.</summary>
    private Point ReadPaintPoint(MouseEventArgs args)
    {
        var pointer = args.GetPosition(PaintSurface);
        var document = paint.Document;
        return PaintSurface.ActualWidth <= 0 || PaintSurface.ActualHeight <= 0
            ? new Point(-1, -1)
            : new Point(pointer.X / PaintSurface.ActualWidth * document.Width, pointer.Y / PaintSurface.ActualHeight * document.Height);
    }

    /// <summary>Tells the workspace how much room the canvas has, so a fitted canvas follows the window size.</summary>
    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs args) => ReportViewport();

    /// <summary>Reports the viewport size in screen pixels, less the margin and outline around the canvas.</summary>
    private void ReportViewport()
    {
        var around = PaintFrame.Margin.Left + PaintFrame.Margin.Right + PaintFrame.BorderThickness.Left + PaintFrame.BorderThickness.Right + 2;
        var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        paint.SetViewport((PaintViewport.ActualWidth - around) * scale, (PaintViewport.ActualHeight - around) * scale);
    }

    /// <summary>Zooms around the pointer when Ctrl is held; otherwise the wheel scrolls as usual.</summary>
    private void OnViewportWheel(object sender, MouseWheelEventArgs args)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        args.Handled = true;
        var anchor = args.GetPosition(PaintSurface);
        var relative = new Point(anchor.X / Math.Max(1, PaintSurface.ActualWidth), anchor.Y / Math.Max(1, PaintSurface.ActualHeight));
        var pointer = args.GetPosition(PaintViewport);
        if (args.Delta > 0)
        {
            paint.ZoomIn();
        }
        else
        {
            paint.ZoomOut();
        }

        // Keep the image pixel that was under the pointer under the pointer after the size change.
        PaintViewport.UpdateLayout();
        var moved = PaintSurface.TranslatePoint(new Point(relative.X * PaintSurface.ActualWidth, relative.Y * PaintSurface.ActualHeight), PaintViewport);
        PaintViewport.ScrollToHorizontalOffset(PaintViewport.HorizontalOffset + moved.X - pointer.X);
        PaintViewport.ScrollToVerticalOffset(PaintViewport.VerticalOffset + moved.Y - pointer.Y);
    }

    /// <summary>Routes canvas shortcuts while leaving text boxes to handle their own keys.</summary>
    private void OnWorkspaceKeyDown(object sender, KeyEventArgs args)
    {
        if (!PaintTab.IsSelected || args.OriginalSource is TextBox || paint.IsBusy)
        {
            return;
        }

        var control = Keyboard.Modifiers == ModifierKeys.Control;
        Action? action = (control, args.Key) switch
        {
            (true, Key.Z) => paint.Undo,
            (true, Key.Y) => paint.Redo,
            (true, Key.OemPlus or Key.Add) => paint.ZoomIn,
            (true, Key.OemMinus or Key.Subtract) => paint.ZoomOut,
            (true, Key.D0 or Key.NumPad0) => paint.FitToWindow,
            (true, Key.D1 or Key.NumPad1) => paint.ZoomToActualSize,
            (false, Key.OemOpenBrackets) when Keyboard.Modifiers == ModifierKeys.None => () => paint.StepBrushSize(larger: false),
            (false, Key.OemCloseBrackets) when Keyboard.Modifiers == ModifierKeys.None => () => paint.StepBrushSize(larger: true),
            _ => null
        };
        if (action is not null)
        {
            action();
            args.Handled = true;
        }
    }

    /// <summary>Reacts to workspace state the screen draws itself: the zoomed canvas size and the pixel grid.</summary>
    private void OnPaintPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(PaintWorkspaceViewModel.Zoom))
        {
            ApplyZoom();
        }
    }

    /// <summary>Creates a display bitmap for a new painting and draws all of it.</summary>
    private void OnPaintDocumentReplaced()
    {
        var document = paint.Document;
        surface = new WriteableBitmap(document.Width, document.Height, 96, 96, PixelFormats.Pbgra32, null);
        pendingArea = Int32Rect.Empty;
        PaintSurface.Source = surface;
        ApplyZoom();
        Draw(new Int32Rect(0, 0, document.Width, document.Height));
    }

    /// <summary>Collects changed areas and redraws them once, just before the next frame is shown.</summary>
    private void OnPaintCanvasChanged(Int32Rect area)
    {
        pendingArea = RasterGeometry.Union(pendingArea, area);
        if (!redrawQueued)
        {
            redrawQueued = true;
            Dispatcher.InvokeAsync(FlushCanvas, DispatcherPriority.Render);
        }
    }

    /// <summary>Redraws the area collected since the last frame.</summary>
    private void FlushCanvas()
    {
        redrawQueued = false;
        var area = pendingArea;
        pendingArea = Int32Rect.Empty;
        Draw(area);
    }

    /// <summary>Flattens one area of the painting into the display bitmap, in bands that bound the working memory.</summary>
    private void Draw(Int32Rect area)
    {
        var document = paint.Document;
        if (surface is null || area.IsEmpty || area.X + area.Width > surface.PixelWidth || area.Y + area.Height > surface.PixelHeight)
        {
            return;
        }

        var stride = area.Width * 4;
        var bandRows = Math.Max(1, DrawBandPixels / area.Width);
        if (drawBuffer.Length < stride * Math.Min(bandRows, area.Height))
        {
            drawBuffer = new byte[stride * Math.Min(bandRows, area.Height)];
        }

        for (var top = area.Y; top < area.Y + area.Height; top += bandRows)
        {
            var band = new Int32Rect(area.X, top, area.Width, Math.Min(bandRows, area.Y + area.Height - top));
            document.CompositeRegion(band, drawBuffer, stride);
            surface.WritePixels(band, drawBuffer, stride, 0);
        }
    }

    /// <summary>Sizes the canvas for the current zoom and shows the pixel grid when single pixels are large enough.</summary>
    private void ApplyZoom()
    {
        var document = paint.Document;
        var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var cell = paint.Zoom / scale;
        PaintSurface.Width = document.Width * cell;
        PaintSurface.Height = document.Height * cell;
        RenderOptions.SetBitmapScalingMode(PaintSurface, paint.Zoom >= 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
        PixelGrid.Visibility = paint.ShowsPixelGrid ? Visibility.Visible : Visibility.Collapsed;
        if (paint.ShowsPixelGrid)
        {
            PixelGrid.Fill = CreatePixelGrid(cell, 1 / scale);
        }
    }

    /// <summary>Builds a tiled brush that draws a thin line on the left and top edge of every image pixel.</summary>
    private static DrawingBrush CreatePixelGrid(double cell, double thickness)
    {
        var lines = new GeometryGroup();
        lines.Children.Add(new LineGeometry(new Point(0, thickness / 2), new Point(cell, thickness / 2)));
        lines.Children.Add(new LineGeometry(new Point(thickness / 2, 0), new Point(thickness / 2, cell)));
        var brush = new DrawingBrush(new GeometryDrawing(null, new Pen(new SolidColorBrush(Color.FromArgb(96, 128, 128, 128)), thickness), lines))
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, cell, cell),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, cell, cell),
            ViewboxUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Shows a status message from the paint workspace in the shared status line.</summary>
    private void OnPaintStatus(PaintStatus status)
    {
        switch (status.Kind)
        {
            case PaintStatusKind.Warning:
                SetWarning(status.Message);
                break;
            default:
                SetStatus(status.Message, error: status.Kind == PaintStatusKind.Error);
                break;
        }
    }

    /// <inheritdoc />
    bool IPaintWorkspaceDialogs.Confirm(string message, string heading) => Ask(message, heading) == MessageBoxResult.Yes;

    /// <inheritdoc />
    string? IPaintWorkspaceDialogs.ChooseImageToOpen()
    {
        var picker = new OpenFileDialog { Filter = RasterInput, CheckFileExists = true, Title = "Open an image" };
        return ShowDialog(picker) == true ? picker.FileName : null;
    }

    /// <inheritdoc />
    PaintExportTarget? IPaintWorkspaceDialogs.ChooseExportTarget()
    {
        var picker = new SaveFileDialog { Filter = RasterOutput, FileName = "painting.png", AddExtension = true, OverwritePrompt = true };
        return ShowDialog(picker) == true ? new PaintExportTarget(picker.FileName, (StudioImageFormat)(picker.FilterIndex - 1)) : null;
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
    private static bool IsWorkspaceError(Exception error) => ImageStudioErrors.IsExpected(error);

    /// <summary>Parses a required bounded integer using invariant decimal digits.</summary>
    private static int ReadInteger(string text, string name, int minimum, int maximum) =>
        ImageStudioErrors.ReadInteger(text, name, minimum, maximum);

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

}

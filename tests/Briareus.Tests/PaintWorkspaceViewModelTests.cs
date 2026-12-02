using System.IO;
using System.Windows;
using System.Windows.Media;
using Briareus.Tools.ImageStudio;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies the rules of the Paint &amp; Filters workspace without a window.</summary>
public sealed class PaintWorkspaceViewModelTests
{
    /// <summary>Exports a PNG even when the JPEG quality field holds text that is not a valid quality.</summary>
    [Fact]
    public async Task Export_IgnoresTheJpegQualityForOtherFormats()
    {
        using var scratch = new ScratchFolder();
        var dialogs = new PreparedDialogs { ExportTarget = new PaintExportTarget(scratch.File("painting.png"), StudioImageFormat.Png) };
        var (workspace, statuses) = Create(dialogs);
        workspace.ExportQualityText = "not a number";
        workspace.BeginStroke(new Point(10, 10));
        workspace.EndStroke();

        await workspace.ExportAsync();

        Assert.True(File.Exists(scratch.File("painting.png")));
        Assert.False(workspace.IsDirty);
        Assert.Equal(PaintStatusKind.Information, statuses[^1].Kind);
        Assert.Contains("PNG", statuses[^1].Message);
    }

    /// <summary>Refuses a JPEG export with an invalid quality, writes nothing, and keeps the painting unsaved.</summary>
    [Fact]
    public async Task Export_ValidatesTheJpegQualityForJpeg()
    {
        using var scratch = new ScratchFolder();
        var dialogs = new PreparedDialogs { ExportTarget = new PaintExportTarget(scratch.File("painting.jpg"), StudioImageFormat.Png) };
        var (workspace, statuses) = Create(dialogs);
        workspace.ExportQualityText = "101";
        workspace.BeginStroke(new Point(10, 10));
        workspace.EndStroke();

        await workspace.ExportAsync();

        Assert.False(File.Exists(scratch.File("painting.jpg")));
        Assert.True(workspace.IsDirty);
        Assert.False(workspace.IsBusy);
        Assert.Equal(PaintStatusKind.Error, statuses[^1].Kind);
        Assert.Contains("JPEG quality", statuses[^1].Message);
    }

    /// <summary>Asks before a new canvas replaces unexported edits, and keeps the painting when the user declines.</summary>
    [Fact]
    public void NewCanvas_AsksBeforeReplacingUnexportedEdits()
    {
        var dialogs = new PreparedDialogs { ConfirmAnswer = false };
        var (workspace, _) = Create(dialogs);
        var original = workspace.Document;
        workspace.CanvasWidthText = "5120";
        workspace.CanvasHeightText = "2880";

        workspace.NewCanvas();
        Assert.Empty(dialogs.Questions);
        Assert.Equal((5120, 2880), (workspace.Document.Width, workspace.Document.Height));
        Assert.Equal("5,120 × 2,880 px", workspace.DimensionsText);

        workspace.BeginStroke(new Point(10, 10));
        workspace.EndStroke();
        var edited = workspace.Document;
        workspace.NewCanvas();

        Assert.Single(dialogs.Questions);
        Assert.Same(edited, workspace.Document);
        Assert.NotSame(original, edited);
    }

    /// <summary>Reports only the painted area while drawing and only the restored area on undo.</summary>
    [Fact]
    public void Stroke_RedrawsOnlyWhatChangedAndCanBeUndone()
    {
        var (workspace, _) = Create(new PreparedDialogs());
        var areas = new List<Int32Rect>();
        workspace.CanvasChanged += areas.Add;
        workspace.BrushSize = 10;

        Assert.True(workspace.BeginStroke(new Point(100, 100)));
        workspace.ContinueStroke(new Point(120, 100));
        workspace.EndStroke();

        Assert.All(areas, area => Assert.True(area.Width <= 40 && area.Height <= 20, $"Redrew {area}."));
        Assert.True(workspace.CanUndo);
        Assert.True(workspace.IsDirty);

        areas.Clear();
        workspace.Undo();

        Assert.Single(areas);
        Assert.False(workspace.CanUndo);
        Assert.True(workspace.CanRedo);
        Assert.Equal(0, workspace.Document.SampleColor(110, 100).A);
    }

    /// <summary>Picks the visible color into the brush color and leaves it alone on a transparent pixel.</summary>
    [Fact]
    public void ColorPicker_CopiesTheVisibleColorIntoTheBrush()
    {
        var (workspace, statuses) = Create(new PreparedDialogs());
        workspace.BrushColorText = "#123456";
        workspace.BeginStroke(new Point(50, 50));
        workspace.EndStroke();
        workspace.BrushColorText = "red";
        workspace.Tool = PaintTool.Eyedropper;

        Assert.False(workspace.BeginStroke(new Point(50, 50)));
        Assert.Equal("#123456", workspace.BrushColorText);

        workspace.BeginStroke(new Point(300, 300));
        Assert.Equal("#123456", workspace.BrushColorText);
        Assert.Equal(PaintStatusKind.Warning, statuses[^1].Kind);

        // Alt+click picks a color whichever tool is selected, without painting.
        workspace.Tool = PaintTool.Brush;
        workspace.BrushColorText = "blue";
        Assert.False(workspace.BeginStroke(new Point(50, 50), pickColor: true));
        Assert.Equal("#123456", workspace.BrushColorText);
        Assert.False(workspace.CanRedo);
    }

    /// <summary>Lists the colors painted with, newest first, without duplicates, up to the limit.</summary>
    [Fact]
    public void RecentColors_KeepTheNewestDistinctColors()
    {
        var (workspace, _) = Create(new PreparedDialogs());
        for (var index = 0; index < PaintWorkspaceViewModel.MaximumRecentColors + 3; index++)
        {
            workspace.BrushColorText = PaintColors.ToHex(Color.FromRgb((byte)index, 0, 0));
            workspace.BeginStroke(new Point(5, 5));
            workspace.EndStroke();
        }

        workspace.BrushColorText = "#050000";
        workspace.BeginStroke(new Point(5, 5));
        workspace.EndStroke();

        Assert.Equal(PaintWorkspaceViewModel.MaximumRecentColors, workspace.RecentColors.Count);
        Assert.Equal("#050000", workspace.RecentColors[0].Hex);
        Assert.Equal(workspace.RecentColors.Count, workspace.RecentColors.Select(swatch => swatch.Hex).Distinct().Count());

        workspace.UseColor(PaintColors.Palette[4]);
        Assert.Equal(PaintColors.Palette[4].Hex, workspace.BrushColorText);
        Assert.Equal("#FFEB3B80", PaintColors.Palette[^1].Hex);
    }

    /// <summary>Reports an invalid brush color instead of painting, and paints nothing on a hidden layer.</summary>
    [Fact]
    public void Stroke_IsRefusedForAnInvalidColorOrAHiddenLayer()
    {
        var (workspace, statuses) = Create(new PreparedDialogs());
        workspace.BrushColorText = "no such color";

        Assert.False(workspace.BeginStroke(new Point(5, 5)));
        Assert.Equal(PaintStatusKind.Error, statuses[^1].Kind);

        workspace.BrushColorText = "#000000";
        workspace.LayerVisible = false;
        Assert.False(workspace.BeginStroke(new Point(5, 5)));
        Assert.Contains("Show the selected layer", statuses[^1].Message);
        Assert.False(workspace.CanUndo);
    }

    /// <summary>Fits the canvas to the viewport until the user zooms, then steps through fixed levels.</summary>
    [Fact]
    public void Zoom_FitsTheViewportUntilTheUserChoosesALevel()
    {
        var (workspace, _) = Create(new PreparedDialogs());
        workspace.SetViewport(320, 480);

        Assert.True(workspace.IsFitToWindow);
        Assert.Equal(0.5, workspace.Zoom);
        Assert.Equal("50%", workspace.ZoomText);

        workspace.ZoomIn();
        Assert.False(workspace.IsFitToWindow);
        Assert.Equal(2 / 3d, workspace.Zoom);
        workspace.SetViewport(6400, 4800);
        Assert.Equal(2 / 3d, workspace.Zoom);

        workspace.ZoomToActualSize();
        workspace.ZoomIn();
        Assert.Equal(1.5, workspace.Zoom);
        Assert.False(workspace.ShowsPixelGrid);

        workspace.SetZoom(8);
        Assert.True(workspace.ShowsPixelGrid);
        workspace.SetZoom(1000);
        Assert.Equal(PaintZoom.Maximum, workspace.Zoom);
        workspace.ZoomIn();
        Assert.Equal(PaintZoom.Maximum, workspace.Zoom);

        workspace.FitToWindow();
        Assert.Equal(10, workspace.Zoom);
    }

    /// <summary>Keeps the fitted zoom when a hidden tab reports a zero-sized viewport.</summary>
    [Fact]
    public void Zoom_PreservesFitWhenViewportIsTemporarilyEmpty()
    {
        var (workspace, _) = Create(new PreparedDialogs());
        workspace.SetViewport(320, 240);
        workspace.SetViewport(0, 0);
        Assert.Equal(0.5, workspace.Zoom);
        workspace.SetViewport(640, 480);
        Assert.Equal(1, workspace.Zoom);
    }

    /// <summary>Refuses off-canvas input and does not mark a fully transparent stroke as an unsaved edit.</summary>
    [Fact]
    public void Stroke_NoOpLeavesPaintingClean()
    {
        var (workspace, statuses) = Create(new PreparedDialogs());
        Assert.False(workspace.BeginStroke(new Point(-1, 0)));
        Assert.False(workspace.BeginStroke(new Point(640, 0)));
        Assert.False(workspace.BeginStroke(new Point(double.NaN, 0)));
        workspace.BrushColorText = "#FF000000";
        workspace.BeginStroke(new Point(5, 5));
        workspace.EndStroke();

        Assert.False(workspace.IsDirty);
        Assert.False(workspace.CanUndo);
        Assert.Equal("No pixels changed.", statuses[^1].Message);
    }

    /// <summary>Reports an absent filter selection before allocating an undo snapshot or editing pixels.</summary>
    [Fact]
    public async Task Filter_RequiresAValidSelection()
    {
        var (workspace, statuses) = Create(new PreparedDialogs());
        workspace.FilterIndex = -1;

        await workspace.ApplyFilterAsync();

        Assert.Equal(PaintStatusKind.Error, statuses[^1].Kind);
        Assert.Contains("Select a filter", statuses[^1].Message);
        Assert.False(workspace.IsBusy);
        Assert.False(workspace.IsDirty);
        Assert.False(workspace.CanUndo);
    }

    /// <summary>Protects layer mutations in the model while export owns the document, even without disabled UI controls.</summary>
    [Fact]
    public async Task Export_BlocksLayerMutationsWhileBusy()
    {
        using var scratch = new ScratchFolder();
        var (workspace, _) = Create(new PreparedDialogs
        {
            ExportTarget = new PaintExportTarget(scratch.File("busy.png"), StudioImageFormat.Png)
        });
        workspace.AddLayer();
        var selected = workspace.SelectedLayer;
        var wasBusy = false;
        workspace.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(workspace.IsBusy) && workspace.IsBusy)
            {
                wasBusy = true;
                workspace.SelectedLayer = workspace.Document.Layers[0];
                workspace.LayerVisible = false;
                workspace.LayerOpacityPercent = 10;
                workspace.AddLayer();
            }
        };

        await workspace.ExportAsync();

        Assert.True(wasBusy);
        Assert.Same(selected, workspace.SelectedLayer);
        Assert.True(workspace.LayerVisible);
        Assert.Equal(100, workspace.LayerOpacityPercent);
        Assert.Equal(2, workspace.Layers.Count);
    }

    /// <summary>Draws a pencil line as whole pixels and steps the brush size with the bracket keys.</summary>
    [Fact]
    public void Pencil_FillsWholePixelsAndBrushSizeSteps()
    {
        var (workspace, _) = Create(new PreparedDialogs());
        workspace.Tool = PaintTool.Pencil;
        workspace.BrushColorText = "#FF0000";
        workspace.BeginStroke(new Point(10.9, 20.1));
        workspace.ContinueStroke(new Point(14.2, 20.8));
        workspace.EndStroke();

        Assert.Equal(Color.FromRgb(255, 0, 0), workspace.Document.SampleColor(10, 20));
        Assert.Equal(Color.FromRgb(255, 0, 0), workspace.Document.SampleColor(14, 20));
        Assert.Equal(0, workspace.Document.SampleColor(12, 19).A);
        Assert.False(workspace.UsesBrushSize);

        workspace.BrushSize = 8;
        workspace.StepBrushSize(larger: true);
        workspace.StepBrushSize(larger: true);
        workspace.StepBrushSize(larger: true);
        Assert.Equal(15, workspace.BrushSize);
        workspace.BrushSize = 100000;
        Assert.Equal(BrushSettings.MaximumSize, workspace.BrushSize);
        Assert.Equal("512 px", workspace.BrushSizeText);
    }

    /// <summary>Selects a new layer, asks before removing one, and tells the canvas to redraw.</summary>
    [Fact]
    public void Layers_AreListedTopFirstAndRemovedOnlyAfterConfirmation()
    {
        var dialogs = new PreparedDialogs { ConfirmAnswer = false };
        var (workspace, statuses) = Create(dialogs);

        workspace.RemoveLayer();
        Assert.Equal(PaintStatusKind.Error, statuses[^1].Kind);

        workspace.AddLayer();
        Assert.Equal(["Paint 1", "Background"], workspace.Layers.Select(layer => layer.Name));
        Assert.Equal("Paint 1", workspace.SelectedLayer!.Name);

        workspace.SelectedLayer = null;
        Assert.Equal("Paint 1", workspace.SelectedLayer!.Name);

        workspace.RemoveLayer();
        Assert.Equal(2, workspace.Layers.Count);

        dialogs.ConfirmAnswer = true;
        var redraws = 0;
        workspace.CanvasChanged += _ => redraws++;
        workspace.RemoveLayer();

        Assert.Equal(["Background"], workspace.Layers.Select(layer => layer.Name));
        Assert.Equal(1, redraws);
    }

    /// <summary>Opens a chosen image as the painting and reports a file that is not an image.</summary>
    [Fact]
    public async Task OpenImage_ReplacesThePaintingOrReportsTheFailure()
    {
        using var scratch = new ScratchFolder();
        var image = scratch.File("source.png");
        ImageStudioImaging.WriteAtomically(image, overwrite: true, stream =>
            ImageStudioImaging.Encode(new StudioRaster(3, 2, new byte[24]), StudioImageFormat.Png, 100, stream));
        File.WriteAllText(scratch.File("broken.png"), "not an image");
        var dialogs = new PreparedDialogs { ImageToOpen = image };
        var (workspace, statuses) = Create(dialogs);
        var replaced = 0;
        workspace.DocumentReplaced += () => replaced++;

        await workspace.OpenImageAsync();
        Assert.Equal((3, 2), (workspace.Document.Width, workspace.Document.Height));
        Assert.Equal(1, replaced);
        Assert.Equal("3", workspace.CanvasWidthText);

        dialogs.ImageToOpen = scratch.File("broken.png");
        await workspace.OpenImageAsync();
        Assert.Equal(PaintStatusKind.Error, statuses[^1].Kind);
        Assert.Equal(1, replaced);
        Assert.False(workspace.IsBusy);
        Assert.Null(workspace.PendingWork);
    }

    /// <summary>Creates a workspace and collects the statuses it reports.</summary>
    private static (PaintWorkspaceViewModel Workspace, List<PaintStatus> Statuses) Create(PreparedDialogs dialogs)
    {
        var workspace = new PaintWorkspaceViewModel(dialogs);
        var statuses = new List<PaintStatus>();
        workspace.StatusChanged += statuses.Add;
        return (workspace, statuses);
    }

    /// <summary>Answers the workspace's questions with prepared values and records what was asked.</summary>
    private sealed class PreparedDialogs : IPaintWorkspaceDialogs
    {
        /// <summary>Gets the confirmation questions that were asked.</summary>
        public List<string> Questions { get; } = [];

        /// <summary>Gets or sets the answer to every confirmation.</summary>
        public bool ConfirmAnswer { get; set; } = true;

        /// <summary>Gets or sets the image the user "chooses" to open.</summary>
        public string? ImageToOpen { get; set; }

        /// <summary>Gets or sets the destination the user "chooses" for an export.</summary>
        public PaintExportTarget? ExportTarget { get; set; }

        /// <inheritdoc />
        public bool Confirm(string message, string heading)
        {
            Questions.Add(message);
            return ConfirmAnswer;
        }

        /// <inheritdoc />
        public string? ChooseImageToOpen() => ImageToOpen;

        /// <inheritdoc />
        public PaintExportTarget? ChooseExportTarget() => ExportTarget;
    }

    /// <summary>Provides a temporary folder that is deleted with its files.</summary>
    private sealed class ScratchFolder : IDisposable
    {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("BriareusPaintTest-");

        /// <summary>Returns the path of a file in the folder.</summary>
        public string File(string name) => Path.Combine(folder.FullName, name);

        /// <inheritdoc />
        public void Dispose() => folder.Delete(recursive: true);
    }
}
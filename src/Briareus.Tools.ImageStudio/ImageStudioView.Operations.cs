using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Briareus.Tools.ImageStudio;

/// <summary>Coordinates the SVG, Windows icon, and batch-conversion workspaces.</summary>
public partial class ImageStudioView
{
    private const int MaximumBatchFiles = 128;
    private const string SvgFilter = "SVG image|*.svg";
    private const string AllMasterInputs = "Image sources|*.svg;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.wdp|All files|*.*";
    private readonly List<string> batchPaths = [];
    private CancellationTokenSource? batchOperation;
    private Task<BatchSummary>? batchWork;
    private StudioRaster? iconMaster;
    private Task? iconWork;

    /// <summary>Loads an SVG source file and previews the supported markup.</summary>
    private void OnOpenSvg(object sender, RoutedEventArgs args) => RunAction(() =>
    {
        if (svgDirty && Ask("Replace the SVG source? It has changes that have not been saved.", "Replace SVG") != MessageBoxResult.Yes)
        {
            return;
        }

        var picker = new OpenFileDialog { Filter = SvgFilter, CheckFileExists = true, Title = "Open an SVG image" };
        if (ShowDialog(picker) != true)
        {
            return;
        }

        LoadSvgSource(StudioSvg.ReadSource(picker.FileName));
        var opened = $"Opened {Path.GetFileName(picker.FileName)}.";
        try
        {
            ReportSvg(RefreshSvg(), opened);
        }
        catch (Exception error) when (IsWorkspaceError(error))
        {
            // The source is shown for editing, so the picture of the previous file must not stay beside it.
            ClearSvgPreview();
            SetWarning($"{opened} The preview cannot draw it: {error.Message}");
        }
    });

    /// <summary>Saves the SVG source exactly as written, then reports whether the preview can draw it.</summary>
    /// <remarks>A draft is saved even when it uses markup the preview rejects, so work in progress is never trapped.</remarks>
    private void OnSaveSvg(object sender, RoutedEventArgs args) => RunAction(() =>
    {
        var source = SvgCode.Text;
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new FormatException("Enter SVG source before saving.");
        }

        var picker = new SaveFileDialog { Filter = SvgFilter, FileName = "image.svg", AddExtension = true, OverwritePrompt = true };
        if (ShowDialog(picker) != true)
        {
            return;
        }

        ImageStudioImaging.WriteAtomically(picker.FileName, overwrite: true, stream => stream.Write(Encoding.UTF8.GetBytes(source)));
        svgDirty = false;
        var saved = $"Saved {Path.GetFileName(picker.FileName)}.";
        try
        {
            ReportSvg(RefreshSvg(), saved);
        }
        catch (Exception error) when (IsWorkspaceError(error))
        {
            SetWarning($"{saved} The preview cannot draw it yet: {error.Message}");
        }
    });

    /// <summary>Renders the current SVG source without opening a web view.</summary>
    private void OnPreviewSvg(object sender, RoutedEventArgs args) => RunAction(() => ReportSvg(RefreshSvg(), "SVG preview updated."));

    /// <summary>Records that the SVG source differs from what was last opened or saved.</summary>
    private void OnSvgSourceChanged(object sender, TextChangedEventArgs args) => svgDirty = true;

    /// <summary>Replaces the SVG source with content that needs no saving, such as a file just opened.</summary>
    private void LoadSvgSource(string source)
    {
        SvgCode.Text = source;
        svgDirty = false;
    }

    /// <summary>Shows the outcome of an SVG operation and names anything in the source that the preview does not draw.</summary>
    private void ReportSvg(StudioSvgPreview preview, string message)
    {
        if (preview.Unsupported.Count == 0)
        {
            SetStatus(message);
            return;
        }

        SetWarning($"{message} Not drawn: {string.Join(", ", preview.Unsupported)}. The preview and anything exported from it ignore these.");
    }

    /// <summary>Inserts a selected static primitive into the draft source.</summary>
    private void OnInsertSvgShape(object sender, RoutedEventArgs args) => RunAction(() =>
    {
        var fragment = ShapeSelector.SelectedIndex switch
        {
            1 => """<circle cx="128" cy="128" r="36" fill="#73c9b9" />""",
            2 => """<line x1="56" y1="166" x2="197" y2="85" stroke="#f6ca79" stroke-width="3" />""",
            3 => """<path d="M 44,161 C 66,62 136,209 207,95" fill="none" stroke="#70b6fd" stroke-width="4" />""",
            4 => """<text x="48" y="155" font-size="26" font-weight="bold" fill="#f5d37d">Briareus</text>""",
            _ => """<rect x="77" y="90" width="102" height="74" rx="12" fill="#70b6fd" />"""
        };
        var position = SvgCode.Text.LastIndexOf("</svg", StringComparison.Ordinal);
        if (position < 0)
        {
            throw new FormatException("Enter a closing </svg> tag before inserting a shape.");
        }

        SvgCode.Select(position, 0);
        SvgCode.SelectedText = $"  {fragment}{System.Environment.NewLine}";
        ReportSvg(RefreshSvg(), "Inserted the SVG primitive.");
    });

    /// <summary>Exports the vector preview as a static transparent PNG at a multiple of its natural size.</summary>
    private void OnExportSvgRaster(object sender, RoutedEventArgs args) => RunAction(() =>
    {
        var preview = RefreshSvg();
        var size = StudioSvg.ExportSize(preview.Width, preview.Height, SvgExportScale.SelectedIndex + 1);
        var picker = new SaveFileDialog { Filter = "PNG image|*.png", FileName = "vector-image.png", AddExtension = true, OverwritePrompt = true };
        if (ShowDialog(picker) != true)
        {
            return;
        }

        var raster = StudioSvg.RasterizeExact(preview, size.Width, size.Height);
        ImageStudioImaging.WriteAtomically(picker.FileName, overwrite: true,
            stream => ImageStudioImaging.Encode(raster, StudioImageFormat.Png, 100, stream));
        var exported = $"Exported {raster.Width:N0} × {raster.Height:N0} pixels to {Path.GetFileName(picker.FileName)}.";
        if (size.Reduced)
        {
            SetWarning($"{exported} That is smaller than the chosen scale, because an image is limited to " +
                $"{ImageStudioImaging.MaximumDimension:N0} pixels per side and {ImageStudioImaging.MaximumPixels:N0} pixels in total.");
            return;
        }

        ReportSvg(preview, exported);
    });

    /// <summary>Loads the rendered SVG as the icon master and opens its variants.</summary>
    private async void OnSvgToIcon(object sender, RoutedEventArgs args)
    {
        StudioSvgPreview preview;
        StudioRaster raster;
        try
        {
            preview = RefreshSvg();
            raster = StudioSvg.Rasterize(preview, 512, 512);
        }
        catch (Exception error) when (IsWorkspaceError(error))
        {
            SetStatus(error.Message, error: true);
            return;
        }

        if (await SetIconMasterAsync(() => raster, "Current SVG"))
        {
            IconTab.IsSelected = true;
            if (preview.Unsupported.Count > 0)
            {
                ReportSvg(preview, "Icon master loaded from the SVG.");
            }
        }
    }

    /// <summary>Updates the vector preview after successfully parsing and rendering its current source.</summary>
    private StudioSvgPreview RefreshSvg()
    {
        var preview = StudioSvg.Render(SvgCode.Text);
        SvgPreview.Source = preview.Image;
        var size = $"Vector preview · {preview.Width:N0} × {preview.Height:N0}";
        SvgHeading.Text = preview.Unsupported.Count == 0 ? size : $"{size} · {preview.Unsupported.Count:N0} not drawn";
        return preview;
    }

    /// <summary>Removes the vector preview when the current source cannot be drawn.</summary>
    private void ClearSvgPreview()
    {
        SvgPreview.Source = null;
        SvgHeading.Text = "Vector preview · not available";
    }

    /// <summary>Reads a raster or SVG icon master selected by the operator.</summary>
    private async void OnOpenIconMaster(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFileDialog { Filter = AllMasterInputs, CheckFileExists = true, Title = "Open an icon master" };
        if (iconWork is not null || ShowDialog(picker) != true)
        {
            return;
        }

        var source = picker.FileName;
        Func<StudioRaster> load = () => ImageStudioImaging.Load(source);
        if (Path.GetExtension(source).Equals(".svg", StringComparison.OrdinalIgnoreCase))
        {
            // Vector drawing uses the screen's drawing objects, so it stays on this thread; it is small and quick.
            try
            {
                var raster = StudioSvg.Rasterize(StudioSvg.Render(StudioSvg.ReadSource(source)), 512, 512);
                load = () => raster;
            }
            catch (Exception error) when (IsWorkspaceError(error))
            {
                SetStatus(error.Message, error: true);
                return;
            }
        }

        await SetIconMasterAsync(load, Path.GetFileName(source));
    }

    /// <summary>Refreshes the multi-resolution icon preview.</summary>
    private async void OnPreviewIcons(object sender, RoutedEventArgs args)
    {
        if (iconMaster is not { } master)
        {
            SetStatus("Open an icon master first.", error: true);
            return;
        }

        await RunIconWorkAsync(async () =>
        {
            await ShowIconVariantsAsync(() => master);
            SetStatus("Refreshed the icon variants.");
        });
    }

    /// <summary>Saves one multi-resolution Windows icon.</summary>
    private async void OnSaveIcon(object sender, RoutedEventArgs args)
    {
        if (iconMaster is not { } master)
        {
            SetStatus("Open an icon master first.", error: true);
            return;
        }

        await RunIconWorkAsync(async () =>
        {
            var sizes = ReadIconSizes();
            var sampler = ReadSampler(IconSampler);
            var picker = new SaveFileDialog { Filter = "Windows icon|*.ico", FileName = "image.ico", AddExtension = true, OverwritePrompt = true };
            if (ShowDialog(picker) != true)
            {
                SetStatus("The icon was not saved.");
                return;
            }

            var destination = picker.FileName;
            await Task.Run(() => ImageStudioImaging.WriteAtomically(destination, overwrite: true,
                stream => ImageStudioImaging.EncodeIcon(master, sizes, sampler, stream)));
            SetStatus($"Saved {sizes.Length} resolutions to {Path.GetFileName(destination)}.");
        });
    }

    /// <summary>Loads an icon master in the background, previews its sizes, and returns whether that succeeded.</summary>
    /// <param name="load">Produces the master image; it runs on a background thread.</param>
    /// <param name="label">The name shown for the master.</param>
    private Task<bool> SetIconMasterAsync(Func<StudioRaster> load, string label) => RunIconWorkAsync(async () =>
    {
        var master = await ShowIconVariantsAsync(load);
        iconMaster = master;
        IconHeading.Text = $"{label} · {master.Width:N0} × {master.Height:N0} px master";
        SetStatus("Icon master loaded. Review the resolution variants and save as a Windows icon.");
    });

    /// <summary>Runs icon work while the icon controls are disabled, and returns whether it finished without error.</summary>
    /// <remarks>
    /// Scaling a large master to every icon size takes long enough to notice, so it never runs on the screen's thread.
    /// </remarks>
    private async Task<bool> RunIconWorkAsync(Func<Task> operation)
    {
        if (iconWork is not null)
        {
            return false;
        }

        IconContent.IsEnabled = false;
        SetStatus("Preparing the icon sizes…");
        try
        {
            iconWork = operation();
            await iconWork;
            return true;
        }
        catch (Exception error) when (IsWorkspaceError(error))
        {
            SetStatus(error.Message, error: true);
            return false;
        }
        finally
        {
            iconWork = null;
            IconContent.IsEnabled = true;
        }
    }

    /// <summary>Scales a master to every requested size in the background, then shows the results.</summary>
    /// <returns>The master the variants were made from.</returns>
    private async Task<StudioRaster> ShowIconVariantsAsync(Func<StudioRaster> load)
    {
        var sizes = ReadIconSizes();
        var sampler = ReadSampler(IconSampler);
        var (master, variants) = await Task.Run(() =>
        {
            var image = load();
            return (image, sizes.Select(size => (ImageSource)ImageStudioImaging.IconFrame(image, size, sampler).ToBitmap()).ToArray());
        });

        IconPreviews.Items.Clear();
        for (var index = 0; index < sizes.Length; index++)
        {
            IconPreviews.Items.Add(CreateIconRow(sizes[index], variants[index]));
        }

        return master;
    }

    /// <summary>Builds one row that shows a true pixel-sized icon over a light and a dark surface.</summary>
    private static Grid CreateIconRow(int size, ImageSource variant)
    {
        var label = new TextBlock { Text = $"{size} × {size}", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(label);
        AddIconPreview(row, 1, size, variant, Color.FromRgb(229, 235, 242), "light");
        AddIconPreview(row, 2, size, variant, Color.FromRgb(21, 28, 39), "dark");
        return row;
    }
    /// <summary>Adds one actual-size icon image on the specified contrast surface.</summary>
    private static void AddIconPreview(Grid row, int column, int size, ImageSource image, Color background, string context)
    {
        var preview = new Image
        {
            Width = size,
            Height = size,
            Source = image,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.None,
            ToolTip = $"{size} × {size} pixel preview on {context}"
        };
        AutomationProperties.SetName(preview, $"{size} by {size} icon on {context}");
        var cell = new Border
        {
            Background = new SolidColorBrush(background),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 6, 0),
            CornerRadius = new CornerRadius(3),
            ClipToBounds = true,
            Child = preview
        };
        Grid.SetColumn(cell, column);
        row.Children.Add(cell);
    }

    /// <summary>Reads a bounded set of unique requested Windows icon sizes.</summary>
    private int[] ReadIconSizes()
    {
        var entries = IconSizes.Text.Split(',', StringSplitOptions.TrimEntries);
        if (entries.Length is < 1 or > 9)
        {
            throw new FormatException("Enter between one and nine comma-separated sizes.");
        }

        return entries.Select(entry => ReadInteger(entry, "Icon size", 1, 256)).Distinct().Order().ToArray();
    }

    /// <summary>Gets the sampler selected by the workspace.</summary>
    private static StudioResampling ReadSampler(ComboBox selector) => selector.SelectedIndex == 1 ? StudioResampling.Nearest : StudioResampling.Smooth;

    /// <summary>Opens the native multiselect dialog for the conversion queue.</summary>
    private void OnAddBatchFiles(object sender, RoutedEventArgs args) => RunAction(() =>
    {
        var picker = new OpenFileDialog { Filter = RasterInput, Multiselect = true, CheckFileExists = true, Title = "Add images to the queue" };
        if (ShowDialog(picker) == true)
        {
            AddBatchFiles(picker.FileNames);
        }
    });

    /// <summary>Clears queued entries while retaining every source and output file.</summary>
    private void OnClearBatch(object sender, RoutedEventArgs args)
    {
        if (batchOperation is null)
        {
            batchPaths.Clear();
            BatchReport.Clear();
            UpdateBatchQueue();
            SetStatus("The conversion queue was cleared.");
        }
    }

    /// <summary>Shows that the idle queue accepts Windows file drops.</summary>
    private void OnBatchDragOver(object sender, DragEventArgs args)
    {
        args.Effects = batchOperation is null && args.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        args.Handled = true;
    }

    /// <summary>Adds dropped files to the local conversion queue.</summary>
    private void OnBatchDrop(object sender, DragEventArgs args)
    {
        if (batchOperation is null && args.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            RunAction(() => AddBatchFiles(paths));
        }
    }

    /// <summary>Adds unique files within the conversion queue limit.</summary>
    private void AddBatchFiles(IEnumerable<string> paths)
    {
        if (batchOperation is not null)
        {
            return;
        }

        foreach (var path in paths.Where(File.Exists))
        {
            if (batchPaths.Count == MaximumBatchFiles)
            {
                SetStatus($"The queue limit is {MaximumBatchFiles} images.");
                break;
            }

            if (!batchPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                batchPaths.Add(path);
            }
        }

        UpdateBatchQueue();
    }

    /// <summary>Updates the queue, current count, and conversion control.</summary>
    private void UpdateBatchQueue()
    {
        BatchQueue.ItemsSource = batchPaths.ToArray();
        QueueCount.Text = $"{batchPaths.Count:N0} images queued";
        BatchRun.IsEnabled = batchOperation is null && batchPaths.Count > 0;
    }

    /// <summary>Runs the conversion queue in the background with cancellation and progress.</summary>
    private async void OnConvertBatch(object sender, RoutedEventArgs args)
    {
        if (batchOperation is not null || batchPaths.Count == 0)
        {
            return;
        }

        BatchOptions options;
        try
        {
            options = ReadBatchOptions();
        }
        catch (Exception exception) when (IsWorkspaceError(exception))
        {
            SetStatus(exception.Message, error: true);
            return;
        }

        var picker = new OpenFolderDialog { Title = "Choose where to save converted images" };
        if (ShowDialog(picker) != true)
        {
            return;
        }

        var paths = batchPaths.ToArray();
        var destination = picker.FolderName;
        using var cancellation = new CancellationTokenSource();
        batchOperation = cancellation;
        BatchRun.IsEnabled = false;
        BatchCancel.IsEnabled = true;
        BatchProgress.Maximum = paths.Length;
        BatchProgress.Value = 0;
        BatchReport.Clear();
        SetStatus("Converting queued images…");
        var progress = new Progress<BatchItemProgress>(item =>
        {
            if (batchOperation == cancellation)
            {
                BatchProgress.Value = item.Completed;
                BatchReport.AppendText(item.Message + System.Environment.NewLine);
                BatchReport.ScrollToEnd();
            }
        });

        try
        {
            batchWork = Task.Run(() => ConvertImages(paths, destination, options, progress, cancellation.Token), cancellation.Token);
            var summary = await batchWork;
            SetStatus($"Saved {summary.Saved:N0} images. {summary.Failed:N0} could not be converted.", error: summary.Failed > 0);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Conversion cancelled. Completed output files are still available.");
        }
        catch (Exception exception) when (IsWorkspaceError(exception))
        {
            SetStatus(exception.Message, error: true);
        }
        finally
        {
            batchWork = null;
            batchOperation = null;
            BatchCancel.IsEnabled = false;
            UpdateBatchQueue();
        }
    }

    /// <summary>Signals a pending batch to stop between completed results.</summary>
    private void OnCancelBatch(object sender, RoutedEventArgs args) => batchOperation?.Cancel();

    /// <summary>Reads immutable conversion settings before starting background work.</summary>
    private BatchOptions ReadBatchOptions()
    {
        var width = ResizeMode.SelectedIndex == 2 ? 1 : ReadInteger(BatchWidth.Text, "Output width", 1, ImageStudioImaging.MaximumDimension);
        var height = ResizeMode.SelectedIndex == 2 ? 1 : ReadInteger(BatchHeight.Text, "Output height", 1, ImageStudioImaging.MaximumDimension);
        var format = (StudioImageFormat)BatchFormat.SelectedIndex;
        var quality = format == StudioImageFormat.Jpeg ? ReadInteger(BatchQuality.Text, "JPEG quality", 1, 100) : 90;
        int? dpi = string.IsNullOrWhiteSpace(BatchDpi.Text) ? null : ReadInteger(BatchDpi.Text, "DPI", 24, 1200);
        return new BatchOptions(format, ResizeMode.SelectedIndex, width, height, ReadSampler(BatchSampler), quality, dpi);
    }

    /// <summary>Converts each selected source and records failures without stopping subsequent images.</summary>
    private static BatchSummary ConvertImages(string[] paths, string destination, BatchOptions options,
        IProgress<BatchItemProgress> progress, CancellationToken cancellation)
    {
        var saved = 0;
        for (var index = 0; index < paths.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var path = paths[index];
            var fileName = Path.GetFileName(path);
            string message;
            try
            {
                var image = ImageStudioImaging.Load(path);
                var (width, height) = options.ResizeMode switch
                {
                    0 => ImageStudioImaging.Fit(image.Width, image.Height, options.Width, options.Height),
                    1 => (options.Width, options.Height),
                    _ => (image.Width, image.Height)
                };
                var resized = ImageStudioImaging.Resize(image, width, height, options.Sampler, cancellation);
                resized = resized with { Dpi = options.Dpi ?? resized.Dpi };
                var output = FindAvailableOutput(destination, Path.GetFileNameWithoutExtension(fileName), width, height, options.Format);
                ImageStudioImaging.WriteAtomically(output, overwrite: false,
                    stream => ImageStudioImaging.Encode(resized, options.Format, options.JpegQuality, stream), cancellation);
                saved++;
                message = $"{fileName} → {Path.GetFileName(output)}";
            }
            catch (Exception error) when (IsWorkspaceError(error))
            {
                message = $"{fileName}: {error.Message}";
            }

            progress.Report(new BatchItemProgress(index + 1, message));
        }

        return new BatchSummary(saved, paths.Length - saved);
    }

    /// <summary>Returns a predictable output name which does not replace existing files.</summary>
    private static string FindAvailableOutput(string directory, string sourceName, int width, int height, StudioImageFormat format)
    {
        var stem = FormattableString.Invariant($"{sourceName}_{width}x{height}");
        var extension = ImageStudioImaging.Extension(format);
        for (var attempt = 1; attempt <= 1024; attempt++)
        {
            var name = attempt == 1 ? stem + extension : stem + "_" + attempt.ToString(CultureInfo.InvariantCulture) + extension;
            var path = Path.Combine(directory, name);
            if (!Path.Exists(path))
            {
                return path;
            }
        }

        throw new IOException("No available output filename could be found for this image.");
    }

    /// <summary>Contains validated settings shared by all files in one queue.</summary>
    private sealed record BatchOptions(StudioImageFormat Format, int ResizeMode, int Width, int Height,
        StudioResampling Sampler, int JpegQuality, int? Dpi);

    /// <summary>Reports the current image and processed entry count.</summary>
    private sealed record BatchItemProgress(int Completed, string Message);

    /// <summary>Counts outputs saved and source files that could not be converted.</summary>
    private sealed record BatchSummary(int Saved, int Failed);
}

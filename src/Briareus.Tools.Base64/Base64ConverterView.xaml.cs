using Microsoft.Win32;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Briareus.Tools.Base64;

/// <summary>Coordinates local Base64 conversions and their native clipboard and file actions.</summary>
public partial class Base64ConverterView : UserControl
{
    private const int PreviewCharacters = 32 * 1024;
    private const string RasterFilter = "Images (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff";

    private ConversionMode mode;
    private ConversionResult? result;
    private int operationVersion;
    private bool busy;
    private bool resetting;
    private bool viewReady;

    /// <summary>Creates an empty workspace and opens the text encoder.</summary>
    public Base64ConverterView()
    {
        InitializeComponent();
        ModeTabs.SelectedIndex = 0;
        DataObject.AddPastingHandler(Input, OnInputPasting);
        viewReady = true;
        ConfigureMode();
    }

    /// <summary>Discards previous inputs and exports when another conversion mode is selected.</summary>
    private void OnModeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!viewReady || !ReferenceEquals(args.Source, ModeTabs) || ModeTabs.SelectedIndex < 0)
        {
            return;
        }

        mode = (ConversionMode)ModeTabs.SelectedIndex;
        ResetWorkspace();
    }

    /// <summary>Clears data retained by the shell when the converter leaves the workspace.</summary>
    private void OnWorkspaceUnloaded(object sender, RoutedEventArgs args) => ResetWorkspace();

    /// <summary>Clears the current data and directs focus to its input control.</summary>
    private void OnClearClicked(object sender, RoutedEventArgs args)
    {
        ResetWorkspace();
        if (UsesTextInput(mode))
        {
            Input.Focus();
        }
        else
        {
            OpenFileButton.Focus();
        }
    }

    /// <summary>Invalidates exports as soon as editable source text changes.</summary>
    private void OnInputChanged(object sender, TextChangedEventArgs args)
    {
        if (!viewReady || resetting)
        {
            return;
        }

        ClearResult();
        UpdateControls();
        SetStatus(Input.Text.Length == 0 ? GetPrompt(mode) : "Select Convert or press Ctrl+Enter.");
    }

    /// <summary>Rejects an oversized paste rather than accepting an incomplete clipboard value.</summary>
    private void OnInputPasting(object sender, DataObjectPastingEventArgs args)
    {
        try
        {
            if (args.DataObject.GetData(DataFormats.UnicodeText) is string clipboardText &&
                clipboardText.Length > Input.MaxLength - Input.Text.Length + Input.SelectionLength)
            {
                args.CancelCommand();
                SetStatus("The pasted text exceeds this conversion's input limit.", isError: true);
            }
        }
        catch (ExternalException)
        {
            args.CancelCommand();
            SetStatus("Windows could not read the clipboard. Try pasting again.", isError: true);
        }
    }

    /// <summary>Handles explicit conversion and bitmap paste shortcuts within the workspace.</summary>
    private async void OnWorkspaceKeyDown(object sender, KeyEventArgs args)
    {
        if (!viewReady || busy || Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        if (args.Key == Key.Return && ConvertButton.IsEnabled)
        {
            args.Handled = true;
            await ConvertInputAsync();
        }
        else if (args.Key == Key.V && mode == ConversionMode.ImageToBase64)
        {
            args.Handled = true;
            await PasteImageAsync();
        }
    }

    /// <summary>Starts conversion of the current editable input.</summary>
    private async void OnConvertClicked(object sender, RoutedEventArgs args) => await ConvertInputAsync();

    /// <summary>Processes text and Base64 input outside the dispatcher.</summary>
    private Task ConvertInputAsync()
    {
        var text = Input.Text;
        var currentMode = mode;
        return RunConversionAsync(() => Task.Run(() => currentMode switch
        {
            ConversionMode.TextToBase64 => new ConversionResult(Base64Codec.EncodeText(text)),
            ConversionMode.Base64ToText => new ConversionResult(Base64Codec.DecodeText(text)),
            ConversionMode.Base64ToImage => DecodeImageInput(text),
            _ => throw new InvalidOperationException("This conversion requires a file.")
        }));
    }

    /// <summary>Decodes an image and retains its original bytes for saving.</summary>
    private static ConversionResult DecodeImageInput(string text)
    {
        var bytes = Base64Images.DecodeBase64(text);
        return new ConversionResult(null, Base64Images.Decode(bytes), bytes);
    }

    /// <summary>Opens a native file picker and converts the selected file's bytes.</summary>
    private async void OnOpenFileClicked(object sender, RoutedEventArgs args)
    {
        var isImage = mode == ConversionMode.ImageToBase64;
        var dialog = new OpenFileDialog
        {
            Title = isImage ? "Select an image" : "Select a file to encode",
            Filter = isImage ? RasterFilter : "All files (*.*)|*.*",
            CheckFileExists = true
        };
        if (!ConfirmDialog(dialog))
        {
            return;
        }

        var path = dialog.FileName;
        await RunConversionAsync(() => Task.Run(async () =>
        {
            var bytes = await Base64Codec.ReadFileAsync(path);
            return new ConversionResult(Base64Codec.EncodeBytes(bytes), isImage ? Base64Images.Decode(bytes) : null,
                SourceName: Path.GetFileName(path));
        }));
    }

    /// <summary>Converts the image currently copied to the Windows clipboard.</summary>
    private async void OnPasteImageClicked(object sender, RoutedEventArgs args) => await PasteImageAsync();

    /// <summary>Reads the clipboard on the dispatcher and encodes a frozen bitmap on a worker.</summary>
    private async Task PasteImageAsync()
    {
        ClearResult();
        UpdateControls();
        BitmapSource? bitmap;
        try
        {
            bitmap = Clipboard.GetImage();
            if (bitmap is null)
            {
                SetStatus("The clipboard does not contain an image.", isError: true);
                return;
            }

            bitmap.Freeze();
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException)
        {
            SetStatus("Windows could not read the clipboard image. Copy it again and retry.", isError: true);
            return;
        }

        await RunConversionAsync(() => Task.Run(() =>
        {
            var bytes = Base64Images.EncodePng(bitmap);
            return new ConversionResult(Base64Codec.EncodeBytes(bytes), Base64Images.Decode(bytes),
                SourceName: "Clipboard image");
        }));
    }

    /// <summary>Copies the complete result as Unicode text or a Windows clipboard image.</summary>
    private void OnCopyClicked(object sender, RoutedEventArgs args)
    {
        if (busy || result is null)
        {
            return;
        }

        try
        {
            if (result.ImageBytes is not null && result.Image is { } image)
            {
                Clipboard.SetImage(image.Preview);
            }
            else if (result.Text is { Length: > 0 } text)
            {
                Clipboard.SetText(text);
            }

            SetStatus("Result copied to the clipboard.");
        }
        catch (ExternalException)
        {
            SetStatus("Windows could not write to the clipboard. Try copying again.", isError: true);
        }
    }

    /// <summary>Saves the complete result or original image bytes after the native save dialog.</summary>
    private async void OnSaveClicked(object sender, RoutedEventArgs args)
    {
        if (busy || result is not { } currentResult)
        {
            return;
        }

        var dialog = CreateSaveDialog(currentResult, mode);
        if (!ConfirmDialog(dialog))
        {
            return;
        }

        var version = BeginOperation("Saving result…");
        try
        {
            if (currentResult.ImageBytes is { } bytes)
            {
                await Base64Codec.SaveBytesAsync(dialog.FileName, bytes);
            }
            else
            {
                await Base64Codec.SaveTextAsync(dialog.FileName, currentResult.Text!);
            }

            if (version == operationVersion)
            {
                SetStatus($"Saved {Path.GetFileName(dialog.FileName)}.");
            }
        }
        catch (Exception exception) when (IsRecoverableOperationError(exception))
        {
            if (version == operationVersion)
            {
                SetStatus($"Could not save the result. {exception.Message}", isError: true);
            }
        }
        finally
        {
            FinishOperation(version);
        }
    }

    /// <summary>Suggests a filename and extension matching the active export.</summary>
    private static SaveFileDialog CreateSaveDialog(ConversionResult result, ConversionMode mode)
    {
        if (result.ImageBytes is not null && result.Image is { } image)
        {
            return new SaveFileDialog
            {
                Title = "Save decoded image",
                FileName = $"decoded{image.Extension}",
                DefaultExt = image.Extension,
                Filter = $"{image.FormatName} image (*{image.Extension})|*{image.Extension}"
            };
        }

        var name = mode switch
        {
            ConversionMode.Base64ToText => "decoded.txt",
            ConversionMode.FileToBase64 or ConversionMode.ImageToBase64 when result.SourceName is { } source => $"{source}.base64.txt",
            _ => "encoded.base64.txt"
        };
        return new SaveFileDialog
        {
            Title = mode == ConversionMode.Base64ToText ? "Save decoded text" : "Save Base64",
            FileName = name,
            DefaultExt = ".txt",
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*"
        };
    }

    /// <summary>Displays a file dialog as owned by the Briareus shell.</summary>
    private bool ConfirmDialog(FileDialog dialog)
    {
        var owner = Window.GetWindow(this);
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true;
    }

    /// <summary>Disables competing actions and publishes a result only if its workspace is still active.</summary>
    private async Task RunConversionAsync(Func<Task<ConversionResult>> convert)
    {
        ClearResult();
        var version = BeginOperation("Converting…");
        try
        {
            var converted = await convert();
            if (version == operationVersion)
            {
                ShowResult(converted);
            }
        }
        catch (Exception exception) when (IsRecoverableOperationError(exception))
        {
            if (version == operationVersion)
            {
                SetStatus(exception.Message, isError: true);
            }
        }
        finally
        {
            FinishOperation(version);
        }
    }

    /// <summary>Recognizes errors from user input, file access, and native raster decoders.</summary>
    private static bool IsRecoverableOperationError(Exception exception) =>
        exception is FormatException or InvalidDataException or IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or ExternalException;

    /// <summary>Marks a busy operation and gives it a version tied to the current workspace.</summary>
    private int BeginOperation(string message)
    {
        busy = true;
        UpdateControls();
        SetStatus(message);
        return ++operationVersion;
    }

    /// <summary>Restores interaction after the current operation completes.</summary>
    private void FinishOperation(int version)
    {
        if (version != operationVersion)
        {
            return;
        }

        busy = false;
        UpdateControls();
    }

    /// <summary>Shows a bounded text preview or a decoded image and records the full output.</summary>
    private void ShowResult(ConversionResult converted)
    {
        result = converted;
        if (converted.Text is { } text)
        {
            var length = Math.Min(text.Length, PreviewCharacters);
            if (length < text.Length && char.IsHighSurrogate(text[length - 1]))
            {
                length--;
            }

            Output.Text = text[..length];
            if (length < text.Length)
            {
                OutputNotice.Text = $"Preview shows {length:N0} of {text.Length:N0} characters. Copy and Save use the full result.";
                OutputNotice.Visibility = Visibility.Visible;
            }
        }

        if (mode == ConversionMode.Base64ToImage && converted.Image is { } image)
        {
            ImagePreview.Source = image.Preview;
            ImageOutputPrompt.Visibility = Visibility.Collapsed;
            OutputNotice.Text = DescribeImage(image);
            OutputNotice.Visibility = Visibility.Visible;
        }
        else if (converted.SourceName is { } name)
        {
            SourceDetails.Text = converted.Image is { } source ? $"{name}\n{DescribeImage(source)}" : name;
            SourcePreview.Source = converted.Image?.Preview;
        }

        SetStatus(converted.Text is { Length: 0 }
            ? "The conversion produced an empty result. Use Save to create an empty file."
            : "Conversion complete.");
    }

    /// <summary>Formats the actual decoded raster type and preview dimensions.</summary>
    private static string DescribeImage(DecodedImage image) =>
        $"{image.FormatName} · {image.Preview.PixelWidth:N0} × {image.Preview.PixelHeight:N0} pixels";

    /// <summary>Clears results and resets both image panes to their mode-specific prompts.</summary>
    private void ClearResult()
    {
        result = null;
        Output.Clear();
        OutputNotice.Text = string.Empty;
        OutputNotice.Visibility = Visibility.Collapsed;
        SourcePreview.Source = null;
        ImagePreview.Source = null;
        ImageOutputPrompt.Visibility = Visibility.Visible;
        SourceDetails.Text = GetPrompt(mode);
    }

    /// <summary>Clears input and undo history and ignores results from earlier operations.</summary>
    private void ResetWorkspace()
    {
        if (!viewReady)
        {
            return;
        }

        operationVersion++;
        busy = false;
        resetting = true;
        Input.IsUndoEnabled = false;
        Input.Clear();
        Input.IsUndoEnabled = true;
        resetting = false;
        ConfigureMode();
    }

    /// <summary>Sets labels, limits, and visible controls for the selected mode.</summary>
    private void ConfigureMode()
    {
        var usesText = UsesTextInput(mode);
        var encodesImage = mode == ConversionMode.ImageToBase64;
        var outputsImage = mode == ConversionMode.Base64ToImage;
        InputHeading.Text = mode switch
        {
            ConversionMode.TextToBase64 => "Text input",
            ConversionMode.ImageToBase64 => "Source image",
            ConversionMode.FileToBase64 => "Source file",
            _ => "Base64 input"
        };
        OutputHeading.Text = mode switch
        {
            ConversionMode.Base64ToText => "Decoded text",
            ConversionMode.Base64ToImage => "Decoded image",
            _ => "Base64 output"
        };

        Input.Visibility = usesText ? Visibility.Visible : Visibility.Collapsed;
        SourcePane.Visibility = usesText ? Visibility.Collapsed : Visibility.Visible;
        ConvertButton.Visibility = Input.Visibility;
        OpenFileButton.Visibility = SourcePane.Visibility;
        PasteImageButton.Visibility = encodesImage ? Visibility.Visible : Visibility.Collapsed;
        Output.Visibility = outputsImage ? Visibility.Collapsed : Visibility.Visible;
        ImageOutputPane.Visibility = outputsImage ? Visibility.Visible : Visibility.Collapsed;
        Input.MaxLength = mode == ConversionMode.TextToBase64 ? Base64Codec.MaxBinaryBytes : Base64Codec.MaxBase64Characters;
        Input.ToolTip = usesText ? GetPrompt(mode) : null;
        OpenFileLabel.Text = encodesImage ? "_Open image…" : "_Open file…";
        OpenFileButton.ToolTip = encodesImage ? "Choose an image file to encode" : "Choose any file to encode";
        CopyLabel.Text = mode switch
        {
            ConversionMode.Base64ToText => "Cop_y text",
            ConversionMode.Base64ToImage => "Cop_y image",
            _ => "Cop_y Base64"
        };
        SaveLabel.Text = mode switch
        {
            ConversionMode.Base64ToText => "_Save text…",
            ConversionMode.Base64ToImage => "_Save image…",
            _ => "_Save Base64…"
        };
        AutomationProperties.SetName(OpenFileButton, OpenFileLabel.Text.Replace("_", "", StringComparison.Ordinal));
        AutomationProperties.SetName(CopyButton, CopyLabel.Text.Replace("_", "", StringComparison.Ordinal));
        AutomationProperties.SetName(SaveButton, SaveLabel.Text.Replace("_", "", StringComparison.Ordinal));

        ClearResult();
        UpdateControls();
        SetStatus(GetPrompt(mode));
    }

    /// <summary>Enables only actions that have the required input or a successful result.</summary>
    private void UpdateControls()
    {
        ModeTabs.IsEnabled = !busy;
        Input.IsReadOnly = busy;
        ConvertButton.IsEnabled = !busy && UsesTextInput(mode) && Input.Text.Length > 0;
        OpenFileButton.IsEnabled = !busy;
        PasteImageButton.IsEnabled = !busy;
        ClearButton.IsEnabled = !busy && (Input.Text.Length > 0 || result is not null);
        CopyButton.IsEnabled = !busy && (result?.Text is { Length: > 0 } || result?.ImageBytes is not null);
        SaveButton.IsEnabled = !busy && result is not null;
    }

    /// <summary>Identifies modes with an editable text input.</summary>
    private static bool UsesTextInput(ConversionMode mode) =>
        mode is not (ConversionMode.ImageToBase64 or ConversionMode.FileToBase64);

    /// <summary>Returns the initial instruction for the selected conversion.</summary>
    private static string GetPrompt(ConversionMode mode) => mode switch
    {
        ConversionMode.TextToBase64 => "Type or paste the text you want to encode.",
        ConversionMode.ImageToBase64 => "Open an image or paste a bitmap from the Windows clipboard.",
        ConversionMode.Base64ToText => "Paste the Base64 text you want to decode.",
        ConversionMode.Base64ToImage => "Paste Base64 or a Base64 image data URL.",
        ConversionMode.FileToBase64 => "Open a file to encode it as Base64.",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    /// <summary>Displays and announces status changes without moving keyboard focus.</summary>
    private void SetStatus(string message, bool isError = false)
    {
        Status.SetResourceReference(ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        if (!string.Equals(Status.Text, message, StringComparison.Ordinal))
        {
            Status.Text = message;
            if (Status.Parent is ScrollViewer viewport)
            {
                viewport.ScrollToTop();
            }

            UIElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>Identifies the conversion represented by each workflow tab.</summary>
    private enum ConversionMode
    {
        /// <summary>Encodes typed or pasted UTF-8 text.</summary>
        TextToBase64,

        /// <summary>Encodes an image file or clipboard bitmap.</summary>
        ImageToBase64,

        /// <summary>Decodes Base64 to UTF-8 text.</summary>
        Base64ToText,

        /// <summary>Decodes Base64 bytes containing a supported image.</summary>
        Base64ToImage,

        /// <summary>Encodes an arbitrary selected file.</summary>
        FileToBase64
    }

    /// <summary>Holds the conversion output and optional image or file metadata.</summary>
    /// <param name="Text">The full text result, when the conversion produces text.</param>
    /// <param name="Image">A frozen image preview, when an image is involved in the conversion.</param>
    /// <param name="ImageBytes">Original decoded image bytes when saving an image is possible.</param>
    /// <param name="SourceName">The selected file or clipboard bitmap name when shown in the source pane.</param>
    private sealed record ConversionResult(string? Text, DecodedImage? Image = null, byte[]? ImageBytes = null,
        string? SourceName = null);
}

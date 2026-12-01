using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Briareus.Tools.Markdown;

/// <summary>Coordinates the Markdown document with native file actions and its offline editing surface.</summary>
public partial class MarkdownEditorView : UserControl
{
    private const string MarkdownFilter = "Markdown files (*.md, *.markdown)|*.md;*.markdown|All files (*.*)|*.*";
    private const string UntitledName = "Untitled.md";
    private readonly CancellationTokenSource lifetime = new();
    private MarkdownWebBridge? bridge;
    private Window? shell;
    private string currentText = "";
    private string savedText = "";
    private string? documentPath;
    private int revision = 1;
    private bool hasUtf8Bom;
    private bool editorReady;
    private bool isBusy;
    private bool closeRequested;
    private bool allowClose;

    /// <summary>Creates the workspace controls before the editor is started.</summary>
    public MarkdownEditorView() => InitializeComponent();

    /// <summary>Gets whether the current native copy differs from the last loaded or saved text.</summary>
    private bool IsDirty => !string.Equals(currentText, savedText, StringComparison.Ordinal);

    /// <summary>Starts the editor once and keeps the same draft when switching tools.</summary>
    private async void OnWorkspaceLoaded(object sender, RoutedEventArgs args)
    {
        if (shell is not null || Window.GetWindow(this) is not { } owner)
        {
            return;
        }

        shell = owner;
        shell.Closing += OnShellClosing;
        shell.Closed += OnShellClosed;
        SystemParameters.StaticPropertyChanged += OnSystemSettingsChanged;

        try
        {
            var editor = new MarkdownWebBridge();
            bridge = editor;
            editor.MarkdownChanged += OnMarkdownChanged;
            editor.FileCommandRequested += OnBrowserFileCommand;
            editor.ImageSelectionRequested += OnImageSelectionRequested;
            editor.EditorError += OnEditorError;
            BrowserHost.Content = editor.Control;
            editor.SetHighContrast(SystemParameters.HighContrast);
            await editor.InitializeAsync(lifetime.Token);
            editor.LoadDocument(currentText, revision);
            editor.SetHighContrast(SystemParameters.HighContrast);
            editorReady = true;
            UpdateFileControls();
            SetStatus("Ready to write.");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (WebView2RuntimeNotFoundException)
        {
            SetStatus("The Markdown Editor requires the Microsoft Edge WebView2 Runtime.", isError: true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetStatus($"The Markdown Editor could not start.{Environment.NewLine}{exception.Message}", isError: true);
        }
    }

    /// <summary>Starts a new document through the normal file-command path.</summary>
    private async void OnNewClicked(object sender, RoutedEventArgs args) => await ExecuteFileCommandAsync("new");

    /// <summary>Opens a local document through the normal file-command path.</summary>
    private async void OnOpenClicked(object sender, RoutedEventArgs args) => await ExecuteFileCommandAsync("open");

    /// <summary>Saves the document through the normal file-command path.</summary>
    private async void OnSaveClicked(object sender, RoutedEventArgs args) => await ExecuteFileCommandAsync("save");

    /// <summary>Saves the document to a chosen path through the normal file-command path.</summary>
    private async void OnSaveAsClicked(object sender, RoutedEventArgs args) => await ExecuteFileCommandAsync("saveAs");

    /// <summary>Handles file shortcuts while focus is outside the embedded editing surface.</summary>
    private async void OnWorkspaceKeyDown(object sender, KeyEventArgs args)
    {
        if (bridge?.Control.IsKeyboardFocusWithin == true)
        {
            return;
        }

        var command = (Keyboard.Modifiers, args.Key) switch
        {
            (ModifierKeys.Control, Key.N) => "new",
            (ModifierKeys.Control, Key.O) => "open",
            (ModifierKeys.Control, Key.S) => "save",
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => "saveAs",
            _ => null
        };
        if (command is not null)
        {
            args.Handled = true;
            await ExecuteFileCommandAsync(command);
        }
    }

    /// <summary>Routes keyboard shortcuts posted by the trusted editor through the native file workflow.</summary>
    private async void OnBrowserFileCommand(string command) => await ExecuteFileCommandAsync(command);

    /// <summary>Opens a native picker and returns only validated raster data from the selected file.</summary>
    private async void OnImageSelectionRequested(int requestId, int documentRevision)
    {
        if (!editorReady || bridge is not { } editor || documentRevision != revision)
        {
            return;
        }

        if (isBusy)
        {
            editor.CompleteImageSelection(requestId, documentRevision, error: "Finish the current file action before inserting an image.");
            return;
        }

        await RunFileOperationAsync(async () =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "Insert Markdown image",
                Filter = "Image files (*.png, *.jpg, *.jpeg, *.gif, *.webp)|*.png;*.jpg;*.jpeg;*.gif;*.webp",
                DefaultDirectory = DefaultDirectory(),
                CheckFileExists = true
            };
            if (dialog.ShowDialog(shell) != true)
            {
                editor.CompleteImageSelection(requestId, documentRevision);
                return;
            }

            try
            {
                var source = await MarkdownImages.ReadDataUrlAsync(dialog.FileName, lifetime.Token);
                editor.CompleteImageSelection(requestId, documentRevision, source, Path.GetFileNameWithoutExtension(dialog.FileName));
            }
            catch (InvalidDataException exception)
            {
                editor.CompleteImageSelection(requestId, documentRevision, error: exception.Message);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                editor.CompleteImageSelection(requestId, documentRevision, error: "The selected image could not be read.");
            }
        });
    }

    /// <summary>Mutates the native draft only when the update belongs to the current document.</summary>
    private void OnMarkdownChanged(string markdown, int documentRevision)
    {
        if (documentRevision == revision && !string.Equals(currentText, markdown, StringComparison.Ordinal))
        {
            currentText = markdown;
            UpdateFileControls();
        }
    }

    /// <summary>Reports browser issues and keeps the last known draft available for recovery.</summary>
    private void OnEditorError(string message, bool disconnected)
    {
        if (disconnected)
        {
            editorReady = false;
            UpdateFileControls();
        }

        SetStatus(message, isError: true);
    }

    /// <summary>Runs native file operations against a current snapshot of the editor.</summary>
    private async Task ExecuteFileCommandAsync(string command)
    {
        if (!editorReady && (!IsDirty || command is not ("save" or "saveAs")))
        {
            return;
        }

        await RunFileOperationAsync(async () =>
        {
            await CaptureActiveDraftAsync();
            switch (command)
            {
                case "new" when await ConfirmReplaceAsync():
                    ReplaceDocument(null, new MarkdownFileContent("", HasUtf8Bom: false));
                    SetStatus("Created a new Markdown document.");
                    break;
                case "open":
                    await OpenDocumentAsync();
                    break;
                case "save":
                    await SaveDocumentAsync(choosePath: false);
                    break;
                case "saveAs":
                    await SaveDocumentAsync(choosePath: true);
                    break;
            }
        });
    }

    /// <summary>Serializes operations and keeps an unsuccessful open or save from losing an active draft.</summary>
    private async Task RunFileOperationAsync(Func<Task> action)
    {
        if (isBusy || lifetime.IsCancellationRequested)
        {
            return;
        }

        isBusy = true;
        UpdateFileControls();
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (DecoderFallbackException)
        {
            SetStatus("This file is not valid UTF-8 Markdown. Save it as UTF-8 and try opening it again.", isError: true);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
                                          or InvalidOperationException or TimeoutException or COMException)
        {
            SetStatus(exception is TimeoutException
                ? "The Markdown editor did not finish reading the draft. Try the file action again."
                : exception.Message, isError: true);
        }
        finally
        {
            isBusy = false;
            UpdateFileControls();
        }
    }

    /// <summary>Captures any edits that the browser has not published yet.</summary>
    private async Task CaptureActiveDraftAsync()
    {
        if (editorReady && bridge is { } editor)
        {
            currentText = await editor.GetSnapshotAsync(revision, lifetime.Token);
            UpdateFileControls();
        }
    }

    /// <summary>Opens the selected file after authorizing replacement of the active document.</summary>
    private async Task OpenDocumentAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open Markdown",
            Filter = MarkdownFilter,
            DefaultDirectory = DefaultDirectory(),
            CheckFileExists = true
        };
        if (dialog.ShowDialog(shell) != true)
        {
            return;
        }

        if (await ConfirmReplaceAsync())
        {
            var file = await MarkdownFiles.ReadAsync(dialog.FileName, lifetime.Token);
            ReplaceDocument(dialog.FileName, file);
            SetStatus($"Opened {Path.GetFileName(dialog.FileName)}.");
        }
    }

    /// <summary>Asks whether to save or discard an edited document before replacing it or closing the app.</summary>
    private async Task<bool> ConfirmReplaceAsync()
    {
        if (!IsDirty)
        {
            return true;
        }

        var answer = MessageBox.Show(shell, $"Save changes to {FileName.Text}?", "Unsaved Markdown changes",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        return answer switch
        {
            MessageBoxResult.Yes => await SaveDocumentAsync(choosePath: false),
            MessageBoxResult.No => true,
            _ => false
        };
    }

    /// <summary>Commits the current text to a UTF-8 file and reports success only after replacement succeeds.</summary>
    private async Task<bool> SaveDocumentAsync(bool choosePath)
    {
        var path = documentPath;
        if (choosePath || path is null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save Markdown",
                FileName = path is null ? UntitledName : Path.GetFileName(path),
                Filter = MarkdownFilter,
                DefaultExt = ".md",
                AddExtension = true,
                OverwritePrompt = true,
                DefaultDirectory = DefaultDirectory()
            };
            if (dialog.ShowDialog(shell) != true)
            {
                return false;
            }

            path = dialog.FileName;
        }

        var writtenText = currentText;
        await MarkdownFiles.WriteAsync(path, writtenText, hasUtf8Bom, lifetime.Token);
        documentPath = path;
        savedText = writtenText;
        UpdateFileControls();
        SetStatus($"Saved {Path.GetFileName(path)}.");
        return true;
    }

    /// <summary>Installs a new document and rejects late updates from the previous view revision.</summary>
    private void ReplaceDocument(string? path, MarkdownFileContent content)
    {
        var next = checked(revision + 1);
        bridge?.LoadDocument(content.Text, next);
        revision = next;
        documentPath = path;
        currentText = savedText = content.Text;
        hasUtf8Bom = content.HasUtf8Bom;
        UpdateFileControls();
    }

    /// <summary>Uses the active file's folder when available, with Documents as the default for a new file.</summary>
    private string DefaultDirectory() => Path.GetDirectoryName(documentPath)
        ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>Updates file actions, draft state, and the accessible document name.</summary>
    private void UpdateFileControls()
    {
        NewButton.IsEnabled = OpenButton.IsEnabled = editorReady && !isBusy;
        SaveButton.IsEnabled = SaveAsButton.IsEnabled = (editorReady || IsDirty) && !isBusy;
        if (bridge is { } editor)
        {
            editor.Control.IsEnabled = editorReady && !isBusy;
        }

        FileName.Text = Path.GetFileName(documentPath) ?? UntitledName;
        FileName.ToolTip = documentPath ?? UntitledName;
        FileState.Text = IsDirty ? "Unsaved changes" : documentPath is null ? "New document" : "Saved";
    }

    /// <summary>Shows and announces a file operation or editor status.</summary>
    private void SetStatus(string message, bool isError = false)
    {
        Status.SetResourceReference(ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        if (Status.Text == message)
        {
            return;
        }

        Status.Text = message;
        if (Status.Parent is ScrollViewer viewport)
        {
            viewport.ScrollToTop();
        }

        UIElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Defers an interactive close until the latest editor text can be checked for changes.</summary>
    private void OnShellClosing(object? sender, CancelEventArgs args)
    {
        if (allowClose || (!editorReady && !IsDirty && !isBusy))
        {
            return;
        }

        args.Cancel = true;
        if (!closeRequested && !isBusy)
        {
            closeRequested = true;
            _ = Dispatcher.InvokeAsync(ConfirmApplicationCloseAsync);
        }
    }

    /// <summary>Resumes shell closing only after the draft is saved, discarded, or already unchanged.</summary>
    private async Task ConfirmApplicationCloseAsync()
    {
        var proceed = false;
        await RunFileOperationAsync(async () =>
        {
            try
            {
                await CaptureActiveDraftAsync();
            }
            catch (TimeoutException)
            {
                proceed = MessageBox.Show(shell, "The editor did not send its latest draft. Close anyway?",
                    "Markdown draft unavailable", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No) == MessageBoxResult.Yes;
                return;
            }

            proceed = await ConfirmReplaceAsync();
        });

        closeRequested = false;
        if (proceed && shell is { } owner)
        {
            allowClose = true;
            owner.Close();
            allowClose = false;
        }
    }

    /// <summary>Releases the browser and event subscriptions when the owning window is closed.</summary>
    private void OnShellClosed(object? sender, EventArgs args)
    {
        if (shell is { } owner)
        {
            owner.Closing -= OnShellClosing;
            owner.Closed -= OnShellClosed;
        }

        SystemParameters.StaticPropertyChanged -= OnSystemSettingsChanged;
        lifetime.Cancel();
        bridge?.Dispose();
        lifetime.Dispose();
    }

    /// <summary>Adapts the editing surface to Windows contrast settings on its dispatcher.</summary>
    private void OnSystemSettingsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast))
        {
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (!lifetime.IsCancellationRequested && editorReady)
                {
                    bridge?.SetHighContrast(SystemParameters.HighContrast);
                }
            });
        }
    }
}

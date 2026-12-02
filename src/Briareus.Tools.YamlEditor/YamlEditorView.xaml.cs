using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Briareus.Tools.YamlEditor;

/// <summary>Coordinates the editable YAML document, validation, and local file actions.</summary>
public partial class YamlEditorView : UserControl
{
    private const string FileFilter = "YAML files (*.yaml, *.yml)|*.yaml;*.yml|All files (*.*)|*.*";
    private const string UntitledName = "Untitled.yaml";
    private readonly DispatcherTimer validationDelay = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private CancellationTokenSource? validationOperation;
    private Window? shell;
    private string? documentPath;
    private bool hasUtf8Bom;
    private bool isFileOperationActive;
    private bool isConfirmingClose;

    /// <summary>Initializes the controls, document state tracking, and validation debounce.</summary>
    public YamlEditorView()
    {
        InitializeComponent();
        validationDelay.Tick += OnValidationDelayTick;
        Source.Document.UndoStack.MarkAsOriginalFile();
        Source.Document.UndoStack.PropertyChanged += OnUndoStateChanged;
        Source.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        UpdateFileState();
    }

    /// <summary>Gets whether there are edits since the document was loaded or last saved.</summary>
    private bool IsDirty => !Source.Document.UndoStack.IsOriginalFile;

    /// <summary>Sets up the draft confirmation and validates the active document.</summary>
    private void OnWorkspaceLoaded(object sender, RoutedEventArgs args)
    {
        if (shell is null && Window.GetWindow(this) is { } owner)
        {
            shell = owner;
            shell.Closing += OnShellClosing;
            shell.Closed += OnShellClosed;
        }

        QueueValidation();
    }

    /// <summary>Pauses validation while the desktop is showing a different tool.</summary>
    private void OnWorkspaceUnloaded(object sender, RoutedEventArgs args) => CancelValidation();

    /// <summary>Marks checked results stale and schedules a fresh check after typing stops.</summary>
    private void OnSourceChanged(object? sender, EventArgs args)
    {
        if (IsLoaded)
        {
            QueueValidation();
        }
    }

    /// <summary>Refreshes the draft status when undo reaches or leaves the last saved point.</summary>
    private void OnUndoStateChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ICSharpCode.AvalonEdit.Document.UndoStack.IsOriginalFile))
        {
            UpdateFileState();
        }
    }

    /// <summary>Displays the one-based location of the current caret.</summary>
    private void OnCaretPositionChanged(object? sender, EventArgs args)
    {
        var caret = Source.TextArea.Caret;
        CaretPositionLabel.Text = $"Line {caret.Line}, column {caret.Column}";
    }

    /// <summary>Restarts the debounce and prevents stale locations from being used.</summary>
    private void QueueValidation()
    {
        CancelValidation();
        DiagnosticCountLabel.Text = "…";
        DiagnosticList.ItemsSource = null;
        DiagnosticList.Visibility = Visibility.Collapsed;
        Source.SetDiagnostics([]);
        ValidationDetailsLabel.Text = "Checking the current source…";
        SetStatus(ValidationStatusLabel, "Checking YAML…");
        validationDelay.Start();
    }

    /// <summary>Stops deferred work and requests cancellation for a running source snapshot.</summary>
    private void CancelValidation()
    {
        validationDelay.Stop();
        validationOperation?.Cancel();
    }

    /// <summary>Starts checking the newest source after the user stops typing.</summary>
    private async void OnValidationDelayTick(object? sender, EventArgs args) => await ValidateSourceAsync();

    /// <summary>Runs validation now and shows the results tab.</summary>
    private async void OnValidateClicked(object sender, RoutedEventArgs args) => await ShowValidationAsync();

    /// <summary>Opens validation without changing or formatting the document.</summary>
    private async Task ShowValidationAsync()
    {
        WorkspaceTabs.SelectedItem = ValidationTab;
        await ValidateSourceAsync();
    }

    /// <summary>Checks an immutable source snapshot off the UI thread and ignores superseded results.</summary>
    private async Task ValidateSourceAsync()
    {
        CancelValidation();
        var operation = new CancellationTokenSource();
        validationOperation = operation;
        var text = Source.Text;
        try
        {
            var result = await Task.Run(() => YamlValidator.Validate(text, operation.Token), operation.Token);
            if (!operation.IsCancellationRequested && IsLoaded)
            {
                ApplyValidation(result);
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(validationOperation, operation))
            {
                validationOperation = null;
            }

            operation.Dispose();
        }
    }

    /// <summary>Refreshes the source markers, results tab, and visible validation summary.</summary>
    private void ApplyValidation(YamlValidationResult result)
    {
        var count = result.Diagnostics.Count;
        DiagnosticCountLabel.Text = count.ToString(CultureInfo.CurrentCulture);
        DiagnosticCountLabel.SetResourceReference(ForegroundProperty, count > 0 ? "ErrorBrush" : "PrimaryTextBrush");
        DiagnosticList.ItemsSource = result.Diagnostics.Select(diagnostic => new DiagnosticEntry(diagnostic)).ToArray();
        DiagnosticList.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Source.SetDiagnostics(result.Diagnostics);

        if (!result.IsValid)
        {
            ValidationDetailsLabel.Text = "Select an error and choose Go to source, or double-click the error.";
            SetStatus(ValidationStatusLabel, count == 1 ? "1 error found" : $"{count:N0} errors found", isError: true);
        }
        else if (result.DocumentCount == 0)
        {
            ValidationDetailsLabel.Text = "Add YAML source to check a document.";
            SetStatus(ValidationStatusLabel, "No YAML documents");
        }
        else
        {
            ValidationDetailsLabel.Text = "No YAML syntax or structural errors found.";
            var documentCount = result.DocumentCount == 1 ? "1 document" : $"{result.DocumentCount:N0} documents";
            SetStatus(ValidationStatusLabel, $"Valid YAML · {documentCount}");
        }
    }

    /// <summary>Enables the jump action only when an error is selected.</summary>
    private void OnDiagnosticSelectionChanged(object sender, SelectionChangedEventArgs args) =>
        JumpButton.IsEnabled = DiagnosticList.SelectedItem is DiagnosticEntry;

    /// <summary>Moves to the selected issue from the validation action bar.</summary>
    private void OnJumpClicked(object sender, RoutedEventArgs args) => GoToSelectedDiagnostic();

    /// <summary>Moves to the issue on the double-clicked row.</summary>
    private void OnDiagnosticDoubleClick(object sender, MouseButtonEventArgs args)
    {
        if (args.OriginalSource is DependencyObject element &&
            ItemsControl.ContainerFromElement(DiagnosticList, element) is ListBoxItem)
        {
            GoToSelectedDiagnostic();
        }
    }

    /// <summary>Supports Enter as a keyboard shortcut for jumping from the results list.</summary>
    private void OnDiagnosticKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter && GoToSelectedDiagnostic())
        {
            args.Handled = true;
        }
    }

    /// <summary>Shows the source tab and waits for its editor to be visible before moving focus.</summary>
    private bool GoToSelectedDiagnostic()
    {
        if (DiagnosticList.SelectedItem is not DiagnosticEntry entry)
        {
            return false;
        }

        WorkspaceTabs.SelectedItem = SourceTab;
        _ = Dispatcher.InvokeAsync(() => Source.GoToDiagnostic(entry.Diagnostic), DispatcherPriority.Input);
        return true;
    }

    /// <summary>Starts a blank draft when the user agrees to replace the current one.</summary>
    private async void OnNewClicked(object sender, RoutedEventArgs args) => await RunFileOperationAsync(NewDocumentAsync);

    /// <summary>Opens a local YAML file through the normal file workflow.</summary>
    private async void OnOpenClicked(object sender, RoutedEventArgs args) => await RunFileOperationAsync(OpenDocumentAsync);

    /// <summary>Saves the current draft to its current or first selected filename.</summary>
    private async void OnSaveClicked(object sender, RoutedEventArgs args) =>
        await RunFileOperationAsync(() => SaveDocumentAsync(choosePath: false));

    /// <summary>Saves the current draft to a selected file path.</summary>
    private async void OnSaveAsClicked(object sender, RoutedEventArgs args) =>
        await RunFileOperationAsync(() => SaveDocumentAsync(choosePath: true));

    /// <summary>Handles native file shortcuts and F7 even when the source editor has focus.</summary>
    private async void OnWorkspaceKeyDown(object sender, KeyEventArgs args)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && args.Key == Key.F7)
        {
            args.Handled = true;
            await ShowValidationAsync();
            return;
        }

        Func<Task>? action = (Keyboard.Modifiers, args.Key) switch
        {
            (ModifierKeys.Control, Key.N) => NewDocumentAsync,
            (ModifierKeys.Control, Key.O) => OpenDocumentAsync,
            (ModifierKeys.Control, Key.S) => () => SaveDocumentAsync(choosePath: false),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => () => SaveDocumentAsync(choosePath: true),
            _ => null
        };
        if (action is not null)
        {
            args.Handled = true;
            await RunFileOperationAsync(action);
        }
    }

    /// <summary>Serializes local file operations, freezes edits, and displays expected I/O failures.</summary>
    private async Task RunFileOperationAsync(Func<Task> operation)
    {
        if (isFileOperationActive)
        {
            return;
        }

        isFileOperationActive = true;
        UpdateFileState();
        try
        {
            await operation();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus(FileStatusLabel, exception.Message, isError: true);
        }
        finally
        {
            isFileOperationActive = false;
            UpdateFileState();
        }
    }

    /// <summary>Replaces the current document with a blank YAML draft after checking for edits.</summary>
    private async Task NewDocumentAsync()
    {
        if (await ConfirmReplaceAsync())
        {
            ReplaceDocument(null, new YamlEditorFileContent(string.Empty, HasUtf8Bom: false));
            SetStatus(FileStatusLabel, "Created a new YAML document.");
        }
    }

    /// <summary>Reads the selected file after the user decides how to handle the current draft.</summary>
    private async Task OpenDocumentAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open YAML",
            Filter = FileFilter,
            DefaultDirectory = DefaultDirectory(),
            CheckFileExists = true
        };
        if (!ShowFileDialog(dialog))
        {
            return;
        }

        if (await ConfirmReplaceAsync())
        {
            var file = await YamlEditorFiles.ReadAsync(dialog.FileName);
            ReplaceDocument(dialog.FileName, file);
            SetStatus(FileStatusLabel, $"Opened {Path.GetFileName(dialog.FileName)}.");
        }
    }

    /// <summary>Saves, discards, or keeps an unsaved draft according to the user's decision.</summary>
    private async Task<bool> ConfirmReplaceAsync()
    {
        if (!IsDirty)
        {
            return true;
        }

        return AskAboutDraft() switch
        {
            MessageBoxResult.Yes => await SaveDocumentAsync(choosePath: false),
            MessageBoxResult.No => true,
            _ => false
        };
    }

    /// <summary>Asks whether to save, discard, or keep the current unsaved draft.</summary>
    private MessageBoxResult AskAboutDraft()
    {
        var question = $"Save changes to {FileNameLabel.Text}?";
        const string title = "Unsaved YAML changes";
        return shell is { } owner
            ? MessageBox.Show(owner, question, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes)
            : MessageBox.Show(question, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
    }

    /// <summary>Writes the exact draft text and marks it saved only after the target has been replaced.</summary>
    private async Task<bool> SaveDocumentAsync(bool choosePath)
    {
        var path = documentPath;
        if (choosePath || path is null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save YAML",
                FileName = Path.GetFileName(path) ?? UntitledName,
                Filter = FileFilter,
                DefaultExt = ".yaml",
                AddExtension = true,
                OverwritePrompt = true,
                DefaultDirectory = DefaultDirectory()
            };
            if (!ShowFileDialog(dialog))
            {
                return false;
            }

            path = dialog.FileName;
        }

        await YamlEditorFiles.WriteAsync(path, Source.Text, hasUtf8Bom);
        documentPath = path;
        Source.Document.UndoStack.MarkAsOriginalFile();
        SetStatus(FileStatusLabel, $"Saved {Path.GetFileName(path)}.");
        return true;
    }

    /// <summary>Shows a native picker anchored to the desktop when the owner is known.</summary>
    private bool ShowFileDialog(FileDialog dialog) =>
        (shell is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;

    /// <summary>Uses the active document folder when selecting another file.</summary>
    private string DefaultDirectory() => Path.GetDirectoryName(documentPath)
        ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>Installs the new document, resets file tracking, and displays its source.</summary>
    private void ReplaceDocument(string? path, YamlEditorFileContent file)
    {
        documentPath = path;
        hasUtf8Bom = file.HasUtf8Bom;
        Source.Text = file.Text;
        Source.Document.UndoStack.ClearAll();
        Source.Document.UndoStack.MarkAsOriginalFile();
        WorkspaceTabs.SelectedItem = SourceTab;
        QueueValidation();
    }

    /// <summary>Refreshes the file actions and exposes the current filename and saved state.</summary>
    private void UpdateFileState()
    {
        NewButton.IsEnabled = OpenButton.IsEnabled = SaveButton.IsEnabled = SaveAsButton.IsEnabled = !isFileOperationActive;
        Source.IsReadOnly = isFileOperationActive;
        FileNameLabel.Text = Path.GetFileName(documentPath) ?? UntitledName;
        FileNameLabel.ToolTip = documentPath ?? UntitledName;
        FileStateLabel.Text = IsDirty ? "Unsaved changes" : documentPath is null ? "New document" : "Saved";
    }

    /// <summary>Updates a visible status and announces changes through UI Automation.</summary>
    private static void SetStatus(TextBlock label, string message, bool isError = false)
    {
        label.SetResourceReference(ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        if (label.Text != message)
        {
            label.Text = message;
            UIElementAutomationPeer.CreatePeerForElement(label)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>Honors the draft decision and defers window closing while a requested save executes.</summary>
    private void OnShellClosing(object? sender, CancelEventArgs args)
    {
        if (args.Cancel)
        {
            return;
        }

        if (isConfirmingClose || isFileOperationActive)
        {
            args.Cancel = true;
        }
        else if (IsDirty)
        {
            var decision = AskAboutDraft();
            args.Cancel = decision != MessageBoxResult.No;
            if (decision == MessageBoxResult.Yes)
            {
                isConfirmingClose = true;
                _ = Dispatcher.InvokeAsync(SaveBeforeApplicationCloseAsync);
            }
        }
    }

    /// <summary>Requests a close again only after the selected save succeeds.</summary>
    private async Task SaveBeforeApplicationCloseAsync()
    {
        var saved = false;
        await RunFileOperationAsync(async () => saved = await SaveDocumentAsync(choosePath: false));
        isConfirmingClose = false;
        if (saved)
        {
            shell?.Close();
        }
    }

    /// <summary>Releases the shell subscriptions and pending checker when the app exits.</summary>
    private void OnShellClosed(object? sender, EventArgs args)
    {
        if (shell is { } owner)
        {
            owner.Closing -= OnShellClosing;
            owner.Closed -= OnShellClosed;
        }

        CancelValidation();
    }

    /// <summary>Supplies location and full text for each accessible validation row.</summary>
    /// <param name="Diagnostic">The reported diagnostic at this source location.</param>
    private sealed record DiagnosticEntry(YamlDiagnostic Diagnostic)
    {
        /// <summary>Gets the one-based location for the visual heading.</summary>
        public string Location => $"Line {Diagnostic.Line}, column {Diagnostic.Column}";

        /// <summary>Gets the full accessible description and tooltip for the row.</summary>
        public string Description => $"{Location}: {Diagnostic.Message}";
    }
}

using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Briareus.Tools.HtmlEditor;

/// <summary>Coordinates the source files, code diagnostics, and isolated local browser preview.</summary>
public partial class HtmlEditorView : UserControl
{
    private const string StartingPreview = "Starting the local preview…";
    private const string RenderingPreview = "Updating the preview…";
    private const string PendingPreview = "Changes are ready to preview. Choose Run or press Ctrl+Enter.";

    private readonly DispatcherTimer previewTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(400)
    };
    private readonly DispatcherTimer diagnosticTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(300)
    };
    private readonly SourceBuffer html;
    private readonly SourceBuffer css;
    private readonly SourceBuffer javaScript;
    private readonly SourceBuffer typeScript;
    private readonly SourceBuffer[] sources;
    private Window? shell;
    private HtmlPreviewSession? previewSession;
    private CancellationTokenSource? diagnosticCancellation;
    private CancellationTokenSource? renderCancellation;
    private SourceBuffer? requestedScript;
    private int sourceRevision;
    private int renderRequest;
    private int navigationRevision = -1;
    private int displayedRevision = -1;
    private bool workspaceReady;
    private bool applyingSource;
    private bool previewReady;
    private bool previewRunsScript;
    private bool fileBusy;
    private bool closed;

    /// <summary>Creates the source tabs with the starter page and delays browser initialization until the view is loaded.</summary>
    public HtmlEditorView()
    {
        InitializeComponent();
        html = new SourceBuffer(HtmlSource, HtmlSourceKind.Html, "index.html", ".html",
            "HTML files (*.html;*.htm)|*.html;*.htm|All files (*.*)|*.*");
        css = new SourceBuffer(CssSource, HtmlSourceKind.Css, "styles.css", ".css", "CSS files (*.css)|*.css|All files (*.*)|*.*");
        javaScript = new SourceBuffer(JavaScriptSource, HtmlSourceKind.JavaScript, "script.js", ".js",
            "JavaScript files (*.js;*.mjs)|*.js;*.mjs|All files (*.*)|*.*");
        typeScript = new SourceBuffer(TypeScriptSource, HtmlSourceKind.TypeScript, "script.ts", ".ts",
            "TypeScript files (*.ts)|*.ts|All files (*.*)|*.*");
        sources = [html, css, javaScript, typeScript];
        HtmlSource.SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension(".html");
        CssSource.SyntaxHighlighting = HtmlSourceEditor.CreateCssHighlighting();
        JavaScriptSource.SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension(".js");
        TypeScriptSource.SyntaxHighlighting = HtmlSourceEditor.CreateTypeScriptHighlighting();
        foreach (var source in sources)
        {
            source.Editor.TextArea.Caret.PositionChanged += OnCaretMoved;
            source.Editor.Document.UndoStack.PropertyChanged += OnUndoStateChanged;
        }

        previewTimer.Tick += OnPreviewTimerTick;
        diagnosticTimer.Tick += OnDiagnosticTimerTick;
        workspaceReady = true;
        RestoreStarter();
    }

    /// <summary>Gets the source file associated with the selected editor tab.</summary>
    private SourceBuffer ActiveSource => sources[Math.Max(0, SourceTabs.SelectedIndex)];

    /// <summary>Gets the script buffer explicitly selected for Run and Export.</summary>
    private SourceBuffer SelectedScript => ScriptLanguage.SelectedIndex == 1 ? typeScript : javaScript;

    /// <summary>Initializes the browser once and reconnects the cached workspace after a tool switch.</summary>
    private async void OnWorkspaceLoaded(object sender, RoutedEventArgs args)
    {
        if (shell is null && Window.GetWindow(this) is { } owner)
        {
            shell = owner;
            shell.Closing += OnShellClosing;
            shell.Closed += OnShellClosed;
        }

        QueueDiagnostics();
        if (previewSession is not null)
        {
            QueuePreview();
            return;
        }

        SetStatus(StartingPreview);
        try
        {
            var session = new HtmlPreviewSession(Browser);
            previewSession = session;
            session.PreviewLoaded += OnPreviewLoaded;
            session.PreviewFailed += OnPreviewFailed;
            session.ScriptError += OnScriptError;
            await session.InitializeAsync();
            if (closed)
            {
                return;
            }

            previewReady = true;
            RunButton.IsEnabled = true;
            ApplyViewport();
            await RenderPreviewAsync();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (!closed)
            {
                ShowPreviewUnavailable("Install the Microsoft Edge WebView2 Runtime to use the preview.");
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!closed)
            {
                ShowPreviewUnavailable($"The preview could not start.{Environment.NewLine}{exception.Message}");
            }
        }
    }

    /// <summary>Stops queued work while the workspace is outside the shell's visual tree.</summary>
    private void OnWorkspaceUnloaded(object sender, RoutedEventArgs args)
    {
        previewTimer.Stop();
        diagnosticTimer.Stop();
        diagnosticCancellation?.Cancel();
        renderCancellation?.Cancel();
        renderRequest++;
    }

    /// <summary>Protects unsaved source files and waits for an in-progress file operation before closing.</summary>
    private void OnShellClosing(object? sender, CancelEventArgs args)
    {
        if (args.Cancel)
        {
            return;
        }

        if (fileBusy)
        {
            args.Cancel = true;
            SetStatus("Wait for the file operation to finish before closing.");
        }
        else if (sources.Any(source => source.IsModified) &&
                 !ConfirmDiscard("Close Briareus and discard unsaved web source changes?"))
        {
            args.Cancel = true;
        }
    }

    /// <summary>Stops the preview and releases the WebView2 controller when the application closes.</summary>
    private void OnShellClosed(object? sender, EventArgs args)
    {
        closed = true;
        previewTimer.Stop();
        diagnosticTimer.Stop();
        diagnosticCancellation?.Cancel();
        renderCancellation?.Cancel();
        if (shell is not null)
        {
            shell.Closing -= OnShellClosing;
            shell.Closed -= OnShellClosed;
        }

        if (previewSession is { } session)
        {
            session.PreviewLoaded -= OnPreviewLoaded;
            session.PreviewFailed -= OnPreviewFailed;
            session.ScriptError -= OnScriptError;
            session.Dispose();
        }
    }

    /// <summary>Routes the editor's keyboard shortcuts through the same actions as the toolbar.</summary>
    private async void OnWorkspaceKeyDown(object sender, KeyEventArgs args)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        switch (args.Key)
        {
            case Key.Return when previewReady:
                args.Handled = true;
                await RenderPreviewAsync(explicitRun: true);
                break;
            case Key.O when !fileBusy:
                args.Handled = true;
                await OpenSourceAsync();
                break;
            case Key.S when !fileBusy:
                args.Handled = true;
                await SaveSourceAsync();
                break;
        }
    }

    /// <summary>Queues a preview for the current source revision and refreshes editor metadata.</summary>
    private void OnSourceChanged(object sender, EventArgs args)
    {
        if (!workspaceReady || applyingSource)
        {
            return;
        }

        RefreshSourceInfo();
        if (sources.FirstOrDefault(source => ReferenceEquals(sender, source.Editor)) is { } editedSource)
        {
            OnSourceUpdated(editedSource);
        }
    }

    /// <summary>Updates the filename and caret position when the user switches source tabs.</summary>
    private void OnSourceTabChanged(object sender, SelectionChangedEventArgs args)
    {
        if (workspaceReady && ReferenceEquals(args.Source, SourceTabs))
        {
            RefreshSourceInfo();
        }
    }

    /// <summary>Shows the current line and column without announcing every caret move.</summary>
    private void OnCaretMoved(object? sender, EventArgs args)
    {
        if (workspaceReady && !applyingSource)
        {
            UpdatePosition();
        }
    }

    /// <summary>Refreshes the unsaved indicator after undo returns a file to its saved state.</summary>
    private void OnUndoStateChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (workspaceReady && !applyingSource && args.PropertyName == nameof(UndoStack.IsOriginalFile))
        {
            RefreshSourceInfo();
        }
    }

    /// <summary>Discards stale diagnostics and schedules checks for the changed buffer.</summary>
    private void OnSourceUpdated(SourceBuffer source)
    {
        source.Revision++;
        source.DiagnosticsPending = true;
        if (source.Diagnostics.Count != 0)
        {
            source.Diagnostics = [];
            source.Editor.SetDiagnostics(source.Diagnostics);
            RefreshDiagnosticList();
        }

        if (ReferenceEquals(requestedScript, source))
        {
            renderCancellation?.Cancel();
        }

        if (source.Kind is HtmlSourceKind.Html or HtmlSourceKind.Css)
        {
            InvalidatePreview();
        }
        else if (RunScripts.IsChecked == true && ReferenceEquals(SelectedScript, source))
        {
            SetStatus("Script changed. Choose Run to update the preview.");
        }

        QueueDiagnostics();
    }

    /// <summary>Restarts syntax checking after a pause in source edits.</summary>
    private void QueueDiagnostics()
    {
        if (closed || !IsLoaded || !sources.Any(source => source.DiagnosticsPending))
        {
            return;
        }

        diagnosticCancellation?.Cancel();
        diagnosticTimer.Stop();
        diagnosticTimer.Start();
    }

    /// <summary>Checks changed buffers without executing scripts or blocking editor input.</summary>
    private async void OnDiagnosticTimerTick(object? sender, EventArgs args)
    {
        diagnosticTimer.Stop();
        if (closed || !IsLoaded)
        {
            return;
        }

        var pending = sources.Where(source => source.DiagnosticsPending)
            .Select(source => (Source: source, source.Revision, Text: source.Editor.Text)).ToArray();
        using var cancellation = new CancellationTokenSource();
        diagnosticCancellation = cancellation;
        try
        {
            foreach (var (source, revision, text) in pending)
            {
                var diagnostics = await AnalyzeSourceAsync(source.Kind, text, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                ApplyDiagnostics(source, revision, diagnostics);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!closed && IsLoaded && !cancellation.IsCancellationRequested)
            {
                SetStatus($"Could not check source syntax.{Environment.NewLine}{exception.Message}", isError: true);
            }
        }
        finally
        {
            if (ReferenceEquals(diagnosticCancellation, cancellation))
            {
                diagnosticCancellation = null;
            }
        }
    }

    /// <summary>Runs the appropriate parser for the selected source language.</summary>
    private static async Task<IReadOnlyList<HtmlDiagnostic>> AnalyzeSourceAsync(
        HtmlSourceKind kind, string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        if (kind == HtmlSourceKind.Html)
        {
            return await Task.Run(() => HtmlMarkupDiagnostics.Analyze(text), cancellationToken);
        }

        return (await HtmlScriptCompiler.CompileAsync(text, kind, cancellationToken)).Diagnostics;
    }

    /// <summary>Publishes parser messages only for the source snapshot that produced them.</summary>
    private void ApplyDiagnostics(SourceBuffer source, int revision, IReadOnlyList<HtmlDiagnostic> diagnostics)
    {
        if (closed || source.Revision != revision)
        {
            return;
        }

        source.DiagnosticsPending = false;
        source.Diagnostics = diagnostics;
        source.Editor.SetDiagnostics(diagnostics);
        RefreshDiagnosticList();
    }

    /// <summary>Shows accessible problems with severity, language, and location.</summary>
    private void RefreshDiagnosticList()
    {
        var entries = sources.SelectMany(source => source.Diagnostics.Select(diagnostic => new DiagnosticEntry(source, diagnostic)))
            .ToArray();
        DiagnosticList.ItemsSource = entries;
        DiagnosticHeading.Text = $"Problems ({entries.Length})";
        DiagnosticPanel.Visibility = entries.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Opens the selected problem after a pointer double-click.</summary>
    private void OnDiagnosticDoubleClick(object sender, MouseButtonEventArgs args)
    {
        if (args.OriginalSource is DependencyObject element &&
            ItemsControl.ContainerFromElement(DiagnosticList, element) is ListBoxItem)
        {
            GoToSelectedDiagnostic();
        }
    }

    /// <summary>Opens the selected problem when the keyboard or an assistive technology presses Enter.</summary>
    private void OnDiagnosticKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter)
        {
            args.Handled = true;
            GoToSelectedDiagnostic();
        }
    }

    /// <summary>Selects the problem's source tab and reveals its marked location.</summary>
    private void GoToSelectedDiagnostic()
    {
        if (DiagnosticList.SelectedItem is not DiagnosticEntry entry)
        {
            return;
        }

        SourceTabs.SelectedIndex = Array.IndexOf(sources, entry.Source);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (ReferenceEquals(ActiveSource, entry.Source))
            {
                entry.Source.Editor.GoToDiagnostic(entry.Diagnostic);
            }
        }));
    }

    /// <summary>Replaces the pending render whenever source text changes.</summary>
    private void InvalidatePreview()
    {
        sourceRevision++;
        previewTimer.Stop();
        renderCancellation?.Cancel();
        if (!previewReady)
        {
            return;
        }

        if (LivePreview.IsChecked == true)
        {
            QueuePreview();
        }
        else
        {
            SetStatus(PendingPreview);
        }
    }

    /// <summary>Schedules a render after a brief pause in typing.</summary>
    private void QueuePreview()
    {
        if (IsLoaded && !closed && previewReady && LivePreview.IsChecked == true && sourceRevision != displayedRevision)
        {
            previewTimer.Stop();
            previewTimer.Start();
        }
    }

    /// <summary>Starts one render when the typing delay elapses.</summary>
    private async void OnPreviewTimerTick(object? sender, EventArgs args) => await RenderPreviewAsync();

    /// <summary>Applies a change to automatic preview updates.</summary>
    private void OnLivePreviewChanged(object sender, RoutedEventArgs args)
    {
        if (!workspaceReady || !previewReady)
        {
            return;
        }

        if (LivePreview.IsChecked == true)
        {
            QueuePreview();
        }
        else
        {
            previewTimer.Stop();
            renderCancellation?.Cancel();
            renderRequest++;
            if (sourceRevision != displayedRevision)
            {
                SetStatus(PendingPreview);
            }
        }
    }

    /// <summary>Runs the current document and any explicitly enabled script.</summary>
    private async void OnRunClicked(object sender, RoutedEventArgs args) => await RenderPreviewAsync(explicitRun: true);

    /// <summary>Changes script permission without running editor source.</summary>
    private async void OnRunScriptsChanged(object sender, RoutedEventArgs args)
    {
        if (!workspaceReady)
        {
            return;
        }

        var enabled = RunScripts.IsChecked == true;
        ScriptLanguage.IsEnabled = enabled;
        if (enabled)
        {
            SetStatus("Scripts are ready to run. Choose Run or press Ctrl+Enter.");
            return;
        }

        if (requestedScript is not null)
        {
            renderCancellation?.Cancel();
        }

        if (previewRunsScript)
        {
            await RenderPreviewAsync();
        }
        else
        {
            SetStatus("Script execution is off.");
        }
    }

    /// <summary>Selects the script for the next explicit Run or Export.</summary>
    private void OnScriptLanguageChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!workspaceReady || !ReferenceEquals(args.Source, ScriptLanguage) || RunScripts.IsChecked != true)
        {
            return;
        }

        if (requestedScript is not null)
        {
            renderCancellation?.Cancel();
        }

        SetStatus($"{GetLanguageName(SelectedScript.Kind)} selected. Choose Run to update the preview.");
    }

    /// <summary>Composes preview HTML off the dispatcher and only presents the newest source revision.</summary>
    private async Task RenderPreviewAsync(bool explicitRun = false)
    {
        previewTimer.Stop();
        if (!previewReady || !IsLoaded || closed || previewSession is not { } session)
        {
            return;
        }

        renderCancellation?.Cancel();
        using var cancellation = new CancellationTokenSource();
        renderCancellation = cancellation;
        var request = ++renderRequest;
        var revision = sourceRevision;
        var scriptSource = explicitRun && RunScripts.IsChecked == true ? SelectedScript : null;
        requestedScript = scriptSource;
        SetStatus(RenderingPreview);
        try
        {
            var markup = HtmlSource.Text;
            var stylesheet = CssSource.Text;
            string? script = null;
            if (scriptSource is not null)
            {
                var compiled = await CompileScriptAsync(scriptSource, cancellation.Token);
                if (compiled.Diagnostics.Any(diagnostic => !diagnostic.IsWarning))
                {
                    SetStatus("Fix the script errors in Problems before choosing Run.", isError: true);
                    return;
                }

                script = string.IsNullOrWhiteSpace(compiled.Code) ? null : compiled.Code;
            }

            var document = await Task.Run(() => HtmlEditorDocument.CreatePreview(markup, stylesheet, script), cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!CanPresent(request, revision))
            {
                return;
            }

            navigationRevision = revision;
            session.Show(document, allowScripts: script is not null);
            previewRunsScript = script is not null;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!cancellation.IsCancellationRequested && CanPresent(request, revision))
            {
                SetStatus($"Could not update the preview.{Environment.NewLine}{exception.Message}", isError: true);
            }
        }
        finally
        {
            if (ReferenceEquals(renderCancellation, cancellation))
            {
                renderCancellation = null;
                requestedScript = null;
            }
        }
    }

    /// <summary>Compiles the selected script and publishes errors for its current source revision.</summary>
    private async Task<HtmlCompilationResult> CompileScriptAsync(SourceBuffer source, CancellationToken cancellationToken)
    {
        var revision = source.Revision;
        var script = source.Editor.Text;
        var compiled = string.IsNullOrWhiteSpace(script)
            ? new HtmlCompilationResult(string.Empty, [])
            : await HtmlScriptCompiler.CompileAsync(script, source.Kind, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        ApplyDiagnostics(source, revision, compiled.Diagnostics);
        return compiled;
    }

    /// <summary>Checks whether asynchronous composition still represents the currently displayed workspace.</summary>
    private bool CanPresent(int request, int revision) =>
        !closed && IsLoaded && request == renderRequest && revision == sourceRevision;

    /// <summary>Announces an update only when the browser has finished the current navigation.</summary>
    private void OnPreviewLoaded()
    {
        displayedRevision = navigationRevision;
        if (IsLoaded && displayedRevision == sourceRevision && Status.Text == RenderingPreview)
        {
            SetStatus("Preview updated.");
        }
    }

    /// <summary>Surfaces a WebView2 failure without disabling source editing.</summary>
    private void OnPreviewFailed(string message)
    {
        displayedRevision = -1;
        if (IsLoaded)
        {
            SetStatus(message, isError: true);
        }
    }

    /// <summary>Reports a runtime error from an explicitly enabled preview script.</summary>
    private void OnScriptError(string message)
    {
        if (IsLoaded && previewRunsScript)
        {
            SetStatus($"Script error.{Environment.NewLine}{message}", isError: true);
        }
    }

    /// <summary>Replaces the unavailable browser with an accessible diagnostic message.</summary>
    private void ShowPreviewUnavailable(string message)
    {
        Browser.Visibility = Visibility.Collapsed;
        PreviewUnavailable.Text = message;
        PreviewUnavailable.Visibility = Visibility.Visible;
        LivePreview.IsEnabled = false;
        RunButton.IsEnabled = false;
        Viewport.IsEnabled = false;
        SetStatus(message, isError: true);
    }

    /// <summary>Applies the selected preset to the preview pane.</summary>
    private void OnViewportChanged(object sender, SelectionChangedEventArgs args)
    {
        if (workspaceReady && ReferenceEquals(args.Source, Viewport))
        {
            ApplyViewport();
        }
    }

    /// <summary>Recomputes the scale when the split pane changes size.</summary>
    private void OnPreviewSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (workspaceReady && args.WidthChanged)
        {
            ApplyViewport();
        }
    }

    /// <summary>Fits a preset viewport into the available width while keeping its layout viewport size.</summary>
    private void ApplyViewport()
    {
        var availableWidth = PreviewSurface.ActualWidth;
        if (!previewReady || closed || availableWidth <= 0)
        {
            return;
        }

        var targetWidth = Viewport.SelectedIndex switch
        {
            1 => 768,
            2 => 390,
            _ => 0
        };

        if (targetWidth == 0)
        {
            Browser.Width = double.NaN;
            Browser.HorizontalAlignment = HorizontalAlignment.Stretch;
            Browser.ZoomFactor = 1;
            return;
        }

        var visualWidth = Math.Min(targetWidth, availableWidth);
        Browser.Width = visualWidth;
        Browser.HorizontalAlignment = HorizontalAlignment.Center;
        Browser.ZoomFactor = Math.Clamp(visualWidth / targetWidth, 0.25, 1);
    }

    /// <summary>Opens a local file in the selected source tab.</summary>
    private async void OnOpenClicked(object sender, RoutedEventArgs args) => await OpenSourceAsync();

    /// <summary>Reads a file before replacing the corresponding source buffer.</summary>
    private async Task OpenSourceAsync()
    {
        var source = ActiveSource;
        var dialog = new OpenFileDialog
        {
            Title = "Open source file",
            Filter = source.FileFilter,
            CheckFileExists = true
        };
        if (!ShowFileDialog(dialog) || !CanUseSourcePath(source, dialog.FileName) ||
            source.IsModified && !ConfirmDiscard($"Discard unsaved changes in {source.DisplayName}?"))
        {
            return;
        }

        await RunFileOperationAsync(async () =>
        {
            var text = await HtmlEditorDocument.ReadSourceAsync(dialog.FileName);
            UpdateSource(source, text, dialog.FileName);
            RefreshSourceInfo();
            OnSourceUpdated(source);
            SetStatus($"Opened {source.DisplayName}.");
        }, "Could not open the source file.");
    }

    /// <summary>Saves the selected source tab to its current or newly chosen path.</summary>
    private async void OnSaveClicked(object sender, RoutedEventArgs args) => await SaveSourceAsync();

    /// <summary>Writes the selected buffer before marking its current revision as saved.</summary>
    private async Task SaveSourceAsync()
    {
        var source = ActiveSource;
        if (source.Editor.Document.TextLength > HtmlEditorDocument.MaxSourceCharacters)
        {
            SetStatus($"Source files are limited to {HtmlEditorDocument.MaxSourceCharacters:N0} characters.", isError: true);
            return;
        }

        var path = source.Path;
        if (path is null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save source file",
                Filter = source.FileFilter,
                DefaultExt = source.Extension,
                FileName = source.DefaultName
            };
            if (!ShowFileDialog(dialog))
            {
                return;
            }

            path = dialog.FileName;
        }

        if (!CanUseSourcePath(source, path))
        {
            return;
        }

        await RunFileOperationAsync(async () =>
        {
            await HtmlEditorDocument.WriteSourceAsync(path, source.Editor.Text);
            source.Path = path;
            source.Editor.Document.UndoStack.MarkAsOriginalFile();
            RefreshSourceInfo();
            SetStatus($"Saved {source.DisplayName}.");
        }, "Could not save the source file.");
    }

    /// <summary>Saves one standalone HTML document containing CSS and any opted-in script.</summary>
    private async void OnExportClicked(object sender, RoutedEventArgs args)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export standalone HTML",
            Filter = html.FileFilter,
            DefaultExt = html.Extension,
            FileName = "page.html"
        };
        if (!ShowFileDialog(dialog))
        {
            return;
        }

        if (sources.Any(source => PathsMatch(dialog.FileName, source.Path)))
        {
            SetStatus("Choose a different export path. This file is open in the editor.", isError: true);
            return;
        }

        var scriptSource = RunScripts.IsChecked == true ? SelectedScript : null;
        await RunFileOperationAsync(async () =>
        {
            var markup = HtmlSource.Text;
            var stylesheet = CssSource.Text;
            string? script = null;
            if (scriptSource is not null)
            {
                var compiled = await CompileScriptAsync(scriptSource, CancellationToken.None);
                if (compiled.Diagnostics.Any(diagnostic => !diagnostic.IsWarning))
                {
                    SetStatus("Fix the script errors in Problems before exporting HTML.", isError: true);
                    return;
                }

                script = string.IsNullOrWhiteSpace(compiled.Code) ? null : compiled.Code;
            }

            var document = await Task.Run(() => HtmlEditorDocument.ExportStandalone(markup, stylesheet, script));
            await HtmlEditorDocument.WriteSourceAsync(dialog.FileName, document);
            SetStatus($"Exported {Path.GetFileName(dialog.FileName)}.");
        }, "Could not export standalone HTML.");
    }

    /// <summary>Keeps editable source buffers from saving to the same file.</summary>
    private bool CanUseSourcePath(SourceBuffer source, string path)
    {
        if (!sources.Any(other => !ReferenceEquals(source, other) && PathsMatch(path, other.Path)))
        {
            return true;
        }

        SetStatus("The selected file is already open in another source tab. Choose a different file.", isError: true);
        return false;
    }

    /// <summary>Compares a selected file path with an open source file.</summary>
    private static bool PathsMatch(string path, string? sourcePath) =>
        string.Equals(path, sourcePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Lets an owned file action finish before source buffers can be replaced or edited.</summary>
    private async Task RunFileOperationAsync(Func<Task> operation, string errorMessage)
    {
        if (fileBusy)
        {
            return;
        }

        SetFileBusy(true);
        try
        {
            await operation();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
                                          or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            SetStatus($"{errorMessage}{Environment.NewLine}{exception.Message}", isError: true);
        }
        finally
        {
            SetFileBusy(false);
        }
    }

    /// <summary>Disables source mutations and overlapping file actions while a file operation is running.</summary>
    private void SetFileBusy(bool busy)
    {
        fileBusy = busy;
        foreach (var source in sources)
        {
            source.Editor.IsReadOnly = busy;
        }

        OpenButton.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy;
        ExportButton.IsEnabled = !busy;
        StarterButton.IsEnabled = !busy;
    }

    /// <summary>Restores the starter example after protecting any unsaved edits.</summary>
    private void OnStarterClicked(object sender, RoutedEventArgs args)
    {
        if (!sources.Any(source => source.IsModified) ||
            ConfirmDiscard("Restore the starter example and discard unsaved web source changes?"))
        {
            RestoreStarter();
            SetStatus("Starter example restored.");
        }
    }

    /// <summary>Restores the HTML and CSS examples and clears the script buffers.</summary>
    private void RestoreStarter()
    {
        UpdateSource(html, HtmlEditorDocument.StarterHtml, null);
        UpdateSource(css, HtmlEditorDocument.StarterCss, null);
        UpdateSource(javaScript, string.Empty, null);
        UpdateSource(typeScript, string.Empty, null);
        foreach (var source in sources)
        {
            OnSourceUpdated(source);
        }

        RunScripts.IsChecked = false;
        ScriptLanguage.SelectedIndex = 0;
        RefreshSourceInfo();
    }

    /// <summary>Replaces one source buffer and makes its new contents the saved baseline.</summary>
    private void UpdateSource(SourceBuffer source, string value, string? path)
    {
        applyingSource = true;
        try
        {
            source.Editor.Text = value;
            source.Editor.Document.UndoStack.MarkAsOriginalFile();
            source.Path = path;
        }
        finally
        {
            applyingSource = false;
        }
    }

    /// <summary>Updates the selected source filename and dirty marker.</summary>
    private void RefreshSourceInfo()
    {
        var source = ActiveSource;
        SourceName.Text = source.IsModified ? $"{source.DisplayName} · Unsaved" : source.DisplayName;
        SourceName.ToolTip = source.Path ?? source.DisplayName;
        UpdatePosition();
    }

    /// <summary>Shows the one-based caret line and column in the active source tab.</summary>
    private void UpdatePosition()
    {
        var caret = ActiveSource.Editor.TextArea.Caret;
        SourcePosition.Text = $"Ln {caret.Line}, Col {caret.Column}";
    }

    /// <summary>Opens a native file picker using the shell as the modal owner.</summary>
    private bool ShowFileDialog(FileDialog dialog) =>
        (shell is null ? dialog.ShowDialog() : dialog.ShowDialog(shell)) == true;

    /// <summary>Confirms an explicitly selected action that would replace source contents.</summary>
    private bool ConfirmDiscard(string message)
    {
        const string title = "HTML and CSS Editor";
        var result = shell is null
            ? MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(shell, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    /// <summary>Updates and announces a readable status without moving keyboard focus.</summary>
    private void SetStatus(string message, bool isError = false)
    {
        Status.SetResourceReference(TextBlock.ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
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

    /// <summary>Gets the language label used by the source tabs and diagnostic descriptions.</summary>
    private static string GetLanguageName(HtmlSourceKind kind) => kind switch
    {
        HtmlSourceKind.Html => "HTML",
        HtmlSourceKind.Css => "CSS",
        HtmlSourceKind.JavaScript => "JavaScript",
        HtmlSourceKind.TypeScript => "TypeScript",
        _ => kind.ToString()
    };

    /// <summary>Associates an accessible problem summary with its editable source location.</summary>
    private sealed record DiagnosticEntry(SourceBuffer Source, HtmlDiagnostic Diagnostic)
    {
        /// <summary>Gets the language, location, severity, and parser message for display.</summary>
        public string Summary => $"{GetLanguageName(Source.Kind)} · Line {Diagnostic.Line}, column {Diagnostic.Column} · " +
                                 $"{(Diagnostic.IsWarning ? "Warning" : "Error")} · {Diagnostic.Message}";
    }

    /// <summary>Tracks the editor and disk identity of one workspace source file.</summary>
    private sealed class SourceBuffer(
        HtmlSourceEditor editor, HtmlSourceKind kind, string defaultName, string extension, string fileFilter)
    {
        /// <summary>Gets the source control associated with the file.</summary>
        internal HtmlSourceEditor Editor { get; } = editor;

        /// <summary>Gets the language implemented by the source buffer.</summary>
        internal HtmlSourceKind Kind { get; } = kind;

        /// <summary>Gets the suggested basename for a new source file.</summary>
        internal string DefaultName { get; } = defaultName;

        /// <summary>Gets the extension used for a file saved from this tab.</summary>
        internal string Extension { get; } = extension;

        /// <summary>Gets the dialog filter for the source language.</summary>
        internal string FileFilter { get; } = fileFilter;

        /// <summary>Gets or sets the disk path of an opened or saved source file.</summary>
        internal string? Path { get; set; }

        /// <summary>Gets or sets the revision used to reject stale diagnostics.</summary>
        internal int Revision { get; set; }

        /// <summary>Gets or sets whether the current source revision still needs syntax checking.</summary>
        internal bool DiagnosticsPending { get; set; }

        /// <summary>Gets or sets the problems associated with the current revision.</summary>
        internal IReadOnlyList<HtmlDiagnostic> Diagnostics { get; set; } = [];

        /// <summary>Gets whether the buffer differs from the last opened or saved version.</summary>
        internal bool IsModified => !Editor.Document.UndoStack.IsOriginalFile;

        /// <summary>Gets the filename shown beneath the editor.</summary>
        internal string DisplayName => Path is { } path ? System.IO.Path.GetFileName(path) : DefaultName;
    }
}

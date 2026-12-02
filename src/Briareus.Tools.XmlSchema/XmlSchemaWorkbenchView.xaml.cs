using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace Briareus.Tools.XmlSchema;

/// <summary>Coordinates the shared XML source, generated schemas, and local validation workflow.</summary>
public partial class XmlSchemaWorkbenchView : UserControl
{
    private static readonly TimeSpan InferenceDelay = TimeSpan.FromMilliseconds(280);
    private readonly List<XmlSchemaDocument> validationSchemas = [];
    private readonly HashSet<int> editedSchemas = [];
    private CancellationTokenSource? inferenceWork;
    private CancellationTokenSource? validationWork;
    private XmlInferenceResult? inferenceResult;
    private IReadOnlyList<XmlDiagnostic>? validationDiagnostics;
    private Window? shell;
    private bool changingValidationSchema;
    private bool discardConfirmedForClose;

    /// <summary>Creates the workspace and a blank validation schema draft.</summary>
    public XmlSchemaWorkbenchView()
    {
        InitializeComponent();
        ReplaceValidationSchemas([new("Untitled.xsd", "")]);
        XmlEditor.TextArea.Caret.PositionChanged += OnXmlCaretChanged;
        RefreshResult();
    }

    /// <summary>Observes the main window so drafts can be confirmed before the program exits.</summary>
    private void OnWorkspaceLoaded(object sender, RoutedEventArgs args)
    {
        if (shell is null && Window.GetWindow(this) is { } owner)
        {
            shell = owner;
            owner.Closing += OnShellClosing;
            owner.Closed += OnShellClosed;
        }
    }

    /// <summary>Protects unsaved XML and XSD drafts from an accidental application close.</summary>
    private void OnShellClosing(object? sender, CancelEventArgs args)
    {
        if (args.Cancel)
        {
            return;
        }

        if (fileActionRunning)
        {
            args.Cancel = true;
            MessageBox.Show(shell, "Wait for the XML file operation to finish before closing Briareus.",
                "XML Schema", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!discardConfirmedForClose && (XmlHasChanges || editedSchemas.Count > 0))
        {
            discardConfirmedForClose = MessageBox.Show(shell, "Discard the unsaved XML or XSD changes and close Briareus?",
                "XML Schema", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
            args.Cancel = !discardConfirmedForClose;
        }
    }

    /// <summary>Releases background workers and event subscriptions after an accepted close.</summary>
    private void OnShellClosed(object? sender, EventArgs args)
    {
        inferenceWork?.Cancel();
        validationWork?.Cancel();
        if (shell is not null)
        {
            shell.Closing -= OnShellClosing;
            shell.Closed -= OnShellClosed;
        }
    }

    /// <summary>Clears stale results immediately and schedules a fresh syntax check and schema inference.</summary>
    private void OnXmlChanged(object? sender, EventArgs args)
    {
        if (SchemaTabs is null || ValidationEditor is null)
        {
            return;
        }

        UpdateXmlFileName();
        discardConfirmedForClose = false;
        InvalidateValidation();
        inferenceWork?.Cancel();
        inferenceWork = null;
        inferenceResult = null;
        UpdateGeneratedSchemas([]);
        if (!string.IsNullOrWhiteSpace(XmlEditor.Text))
        {
            var work = new CancellationTokenSource();
            inferenceWork = work;
            _ = InferAsync(XmlEditor.Text, work);
        }

        RefreshResult();
    }

    /// <summary>Infers schemas off the dispatcher and applies results only for current source.</summary>
    private async Task InferAsync(string source, CancellationTokenSource work)
    {
        using (work)
        {
            try
            {
                await Task.Delay(InferenceDelay, work.Token);
                var result = await Task.Run(() => XmlSchemaOperations.Infer(source, work.Token), work.Token);
                if (!work.IsCancellationRequested)
                {
                    inferenceResult = result;
                    UpdateGeneratedSchemas(result.Schemas);
                }
            }
            catch (OperationCanceledException) when (work.IsCancellationRequested)
            {
                // A newer edit owns the status.
            }
            finally
            {
                if (ReferenceEquals(inferenceWork, work))
                {
                    inferenceWork = null;
                    RefreshResult();
                }
            }
        }
    }

    /// <summary>Replaces the generated set and shows a schema from the current revision.</summary>
    private void UpdateGeneratedSchemas(IReadOnlyList<XmlSchemaDocument> documents)
    {
        var selectedName = (SchemaSelector.SelectedItem as XmlSchemaDocument)?.Name;
        SchemaSelector.ItemsSource = documents;
        SchemaSelector.SelectedItem = documents.FirstOrDefault(item => item.Name == selectedName) ??
            documents.FirstOrDefault();
        SchemaSelector.IsEnabled = documents.Count > 0;
        SaveGenerated.IsEnabled = documents.Count > 0;
        UseGenerated.IsEnabled = documents.Count > 0;
        SaveGenerated.ToolTip = documents.Count > 1
            ? "Export the primary and companion XSD files together."
            : "Save the generated XSD to a local file.";
    }

    /// <summary>Shows a selected generated XSD as read-only text.</summary>
    private void OnGeneratedSchemaSelected(object sender, SelectionChangedEventArgs args)
    {
        GeneratedEditor.Text = (SchemaSelector.SelectedItem as XmlSchemaDocument)?.Text ?? "";
    }

    /// <summary>Replaces validation source with the explicitly selected schema documents.</summary>
    private void ReplaceValidationSchemas(IReadOnlyList<XmlSchemaDocument> documents)
    {
        discardConfirmedForClose = false;
        var replacements = documents.ToArray();
        validationSchemas.Clear();
        validationSchemas.AddRange(replacements);
        editedSchemas.Clear();
        ValidationSelector.ItemsSource = null;
        ValidationSelector.ItemsSource = validationSchemas;
        ValidationSelector.SelectedIndex = 0;
        InvalidateValidation();
        RefreshResult();
    }

    /// <summary>Shows the selected schema draft without treating document navigation as an edit.</summary>
    private void OnValidationSchemaSelected(object sender, SelectionChangedEventArgs args)
    {
        changingValidationSchema = true;
        try
        {
            ValidationEditor.Text = ValidationSelector.SelectedItem is XmlSchemaDocument item
                ? validationSchemas[ValidationSelector.SelectedIndex].Text : "";
            ValidationEditor.Document.UndoStack.ClearAll();
        }
        finally
        {
            changingValidationSchema = false;
        }

        RefreshResult();
    }

    /// <summary>Stores schema edits and invalidates validation against an earlier draft.</summary>
    private void OnValidationSchemaChanged(object? sender, EventArgs args)
    {
        if (changingValidationSchema || ValidationSelector?.SelectedIndex is not >= 0)
        {
            return;
        }

        var index = ValidationSelector.SelectedIndex;
        discardConfirmedForClose = false;
        validationSchemas[index] = validationSchemas[index] with { Text = ValidationEditor.Text };
        editedSchemas.Add(index);
        InvalidateValidation();
        RefreshResult();
    }

    /// <summary>Copies the current generated documents into the editable validation workflow.</summary>
    private void OnUseGenerated(object sender, RoutedEventArgs args)
    {
        if (!fileActionRunning && inferenceResult?.Schemas is { Count: > 0 } documents && ConfirmSchemaReplacement())
        {
            ReplaceValidationSchemas(documents);
        }
    }

    /// <summary>Executes local XSD validation for the exact XML and schema revisions displayed.</summary>
    private async void OnValidate(object sender, RoutedEventArgs args) => await ValidateAsync();

    /// <summary>Runs the schema processor off the dispatcher and drops superseded results.</summary>
    private async Task ValidateAsync()
    {
        if (!ValidateButton.IsEnabled)
        {
            return;
        }

        var source = XmlEditor.Text;
        var documents = validationSchemas.ToArray();
        InvalidateValidation();
        using var work = new CancellationTokenSource();
        validationWork = work;
        RefreshResult();
        try
        {
            var diagnostics = await Task.Run(() => XmlSchemaOperations.Validate(source, documents, work.Token), work.Token);
            if (!work.IsCancellationRequested)
            {
                validationDiagnostics = diagnostics;
            }
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        {
            // An edit invalidated validation for this revision.
        }
        finally
        {
            if (ReferenceEquals(validationWork, work))
            {
                validationWork = null;
                RefreshResult();
            }
        }
    }

    /// <summary>Forgets validation for inputs that were edited or replaced.</summary>
    private void InvalidateValidation()
    {
        validationWork?.Cancel();
        validationWork = null;
        validationDiagnostics = null;
    }

    /// <summary>Refreshes the status when the operator switches between generation and validation.</summary>
    private void OnTabChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ReferenceEquals(args.OriginalSource, SchemaTabs))
        {
            RefreshResult();
        }
    }

    /// <summary>Updates command availability, the live status, and navigable diagnostics.</summary>
    private void RefreshResult()
    {
        if (StatusText is null || SaveValidationSchema is null)
        {
            return;
        }

        var hasXml = !string.IsNullOrWhiteSpace(XmlEditor.Text);
        var hasSchemas = validationSchemas.Count > 0 &&
            validationSchemas.All(document => !string.IsNullOrWhiteSpace(document.Text));
        ValidateButton.IsEnabled = hasXml && hasSchemas && validationWork is null;
        SaveValidationSchema.IsEnabled = ValidationSelector.SelectedIndex >= 0 &&
            !string.IsNullOrWhiteSpace(ValidationEditor.Text);

        if (!hasXml)
        {
            ShowResult("Type, paste, or open XML to start.", []);
        }
        else if (inferenceResult is { IsWellFormed: false } malformed)
        {
            ShowResult("XML is not well formed.", malformed.Diagnostics);
        }
        else if (SchemaTabs.SelectedItem == ValidationTab)
        {
            RefreshValidationResult(hasSchemas);
        }
        else if (inferenceResult is { Schemas.Count: > 0 } result)
        {
            var output = result.Schemas.Count == 1 ? "1 XSD file" : $"{result.Schemas.Count} XSD files";
            ShowResult($"XML is well formed. Generated {output}.", result.Diagnostics);
        }
        else if (inferenceResult is { } unableToInfer)
        {
            ShowResult("XML is well formed. An XSD could not be inferred.", unableToInfer.Diagnostics);
        }
        else
        {
            ShowResult("Checking XML and generating XSD…", []);
        }
    }

    /// <summary>Refreshes the validation workflow status for the current pair of inputs.</summary>
    private void RefreshValidationResult(bool hasSchemas)
    {
        if (validationWork is not null)
        {
            ShowResult("Validating XML against XSD…", []);
        }
        else if (validationDiagnostics is { } diagnostics)
        {
            var status = diagnostics.Any(item => !item.IsWarning)
                ? "XML did not pass XSD validation."
                : diagnostics.Count > 0 ? "XML passed XSD validation with warnings." : "XML is valid against the loaded XSD.";
            ShowResult(status, diagnostics);
        }
        else
        {
            ShowResult(hasSchemas ? "Ready to validate XML against the loaded XSD." : "Paste or open an XSD to validate the XML.", []);
        }
    }

    /// <summary>Publishes the current status and diagnostics to the screen and automation clients.</summary>
    private void ShowResult(string status, IReadOnlyList<XmlDiagnostic> issues)
    {
        if (!ReferenceEquals(Diagnostics.ItemsSource, issues))
        {
            Diagnostics.ItemsSource = issues;
        }

        Diagnostics.Visibility = issues.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        JumpButton.Visibility = issues.Any(item => item.Line > 0) ? Visibility.Visible : Visibility.Collapsed;
        if (StatusText.Text != status)
        {
            StatusText.Text = status;
            UIElementAutomationPeer.CreatePeerForElement(StatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>Refreshes the source position after a caret movement.</summary>
    private void OnXmlCaretChanged(object? sender, EventArgs args) =>
        XmlCaret.Text = $"Ln {XmlEditor.TextArea.Caret.Line}, Col {XmlEditor.TextArea.Caret.Column}";

    /// <summary>Jumps to the selected or first navigable diagnostic when the status button is pressed.</summary>
    private void OnJumpToIssue(object sender, RoutedEventArgs args) => GoToIssue();

    /// <summary>Jumps to a diagnostic with Enter while preserving list selection.</summary>
    private void OnDiagnosticKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter)
        {
            GoToIssue();
            args.Handled = true;
        }
    }

    /// <summary>Jumps to a selected diagnostic after a double click.</summary>
    private void OnDiagnosticDoubleClick(object sender, MouseButtonEventArgs args)
    {
        if (args.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(Diagnostics, source) is ListBoxItem)
        {
            GoToIssue();
        }
    }

    /// <summary>Moves to the correct XML or XSD input for a parser diagnostic.</summary>
    private void GoToIssue()
    {
        var issue = Diagnostics.SelectedItem as XmlDiagnostic ??
            Diagnostics.Items.OfType<XmlDiagnostic>().FirstOrDefault(item => item.Line > 0);
        if (issue is not { Line: > 0 })
        {
            return;
        }

        if (issue.Source == XmlDiagnosticSource.Schema && issue.SchemaIndex >= 0)
        {
            SchemaTabs.SelectedItem = ValidationTab;
            ValidationSelector.SelectedIndex = issue.SchemaIndex;
            ValidationEditor.GoToLocation(issue.Line, issue.Column);
        }
        else if (issue.Source != XmlDiagnosticSource.Schema)
        {
            XmlEditor.GoToLocation(issue.Line, issue.Column);
        }
    }

    /// <summary>Runs workspace keyboard shortcuts from either tab.</summary>
    private async void OnWorkspaceKeyDown(object sender, KeyEventArgs args)
    {
        switch (args.Key, Keyboard.Modifiers)
        {
            case (Key.O, ModifierKeys.Control):
                args.Handled = true;
                await OpenXmlAsync();
                break;
            case (Key.S, ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)):
                args.Handled = true;
                await SaveXmlAsync(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                break;
            case (Key.Enter, ModifierKeys.Control) when SchemaTabs.SelectedItem == ValidationTab:
                args.Handled = true;
                await ValidateAsync();
                break;
            case (Key.F8, ModifierKeys.None):
                args.Handled = true;
                GoToIssue();
                break;
        }
    }
}

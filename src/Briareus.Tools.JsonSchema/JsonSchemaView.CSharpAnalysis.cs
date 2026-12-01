using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Briareus.JsonSchema.Core;

namespace Briareus.Tools.JsonSchema;

/// <summary>Coordinates live diagnostics and schema generation from the same C# source snapshot.</summary>
public partial class JsonSchemaView
{
    private const string SampleJsonErrorPrefix = "Sample JSON error. ";
    private readonly LatestComputation csharpInspection = new();
    private readonly LatestComputation csharpProjection = new();
    private readonly LatestComputation sampleValidation = new();
    private readonly Dictionary<string, string> sampleDrafts = new(StringComparer.Ordinal);
    private CSharpWorkspaceAnalysis? currentCSharpAnalysis;
    private CSharpProblem[] csharpProblems = [];
    private int selectedCSharpProblemIndex = -1;
    private int csharpErrorCount;
    private long csharpRevision;
    private string? preferredCSharpRoot;
    private string? displayedCSharpRoot;
    private string? generatedSample;
    private bool updatingCSharpRoots;

    /// <summary>Checks the current workspace after typing has paused and replaces any superseded results.</summary>
    private async Task RefreshCSharpAnalysisAsync(TimeSpan debounce = default)
    {
        var revision = ++csharpRevision;
        csharpInspection.Cancel();
        csharpProjection.Cancel();
        currentCSharpAnalysis = null;
        if (CSharpRootType.SelectedItem is string selected)
        {
            preferredCSharpRoot = selected;
        }

        PreserveEditedSample();
        ResetCSharpPreview();
        SetCSharpRootChoices([]);
        SetCSharpProblems([]);

        if (csharpFiles.Sum(file => (long)file.Buffer.TextLength) > ToolFiles.MaxSourceCharacters)
        {
            SetCSharpWorkspaceStatus("The combined C# source exceeds the four million character limit.", isError: true);
            return;
        }

        var sources = CSharpSourceSnapshot();
        if (sources.Values.All(string.IsNullOrWhiteSpace))
        {
            SetCSharpWorkspaceStatus("Type or paste a C# model, or add source files to get started.");
            return;
        }

        SetCSharpWorkspaceStatus("Checking C# source…");
        CSharpWorkspaceAnalysis? analysis = null;
        await csharpInspection.RunAsync(
            token => JsonSchemaOperations.AnalyzeCSharp(sources, token),
            result => analysis = result,
            error => SetCSharpWorkspaceStatus(error.Message, isError: true),
            debounce);

        if (analysis is null || revision != csharpRevision)
        {
            return;
        }

        if (analysis.DiagnosticCount > 0)
        {
            SetCSharpProblems(analysis.Diagnostics, analysis.DiagnosticCount);
            ReportCSharpProblem(csharpProblems[0]);
            return;
        }

        if (analysis.RootTypes.Count == 0)
        {
            SetCSharpWorkspaceStatus("No root model types found. Add a concrete class, record, struct, or enum.");
            return;
        }

        currentCSharpAnalysis = analysis;
        SetCSharpRootChoices(analysis.RootTypes);
        await UpdateCSharpProjectionAsync();
    }

    /// <summary>Restores the selected root type when it is still available in the current snapshot.</summary>
    private void SetCSharpRootChoices(IReadOnlyList<string> roots)
    {
        updatingCSharpRoots = true;
        try
        {
            CSharpRootType.ItemsSource = roots;
            CSharpRootType.SelectedItem = preferredCSharpRoot is { } preferred && roots.Contains(preferred, StringComparer.Ordinal)
                ? preferred
                : roots.FirstOrDefault();
            CSharpRootType.IsEnabled = !loadingSources && roots.Count > 0;
        }
        finally
        {
            updatingCSharpRoots = false;
        }
    }

    /// <summary>Recalculates schema and sample JSON when the user selects a different model type.</summary>
    private async void CSharpRootTypeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (viewReady && !updatingCSharpRoots && !loadingSources && CSharpRootType.SelectedItem is string selected)
        {
            preferredCSharpRoot = selected;
            await UpdateCSharpProjectionAsync();
        }
    }

    /// <summary>Generates the schema and sample from the selected type and its already analyzed source.</summary>
    private async Task UpdateCSharpProjectionAsync()
    {
        PreserveEditedSample();
        csharpProjection.Cancel();
        ResetCSharpPreview();
        if (currentCSharpAnalysis is not { } analysis || CSharpRootType.SelectedItem is not string rootType)
        {
            return;
        }

        SetCSharpWorkspaceStatus($"Generating schema and JSON for {rootType}…");
        await csharpProjection.RunAsync(
            () => analysis.Generate(rootType),
            result =>
            {
                displayedCSharpRoot = rootType;
                generatedSample = result.Json;
                SourceSchema.Text = result.Schema;
                SampleJson.Text = sampleDrafts.GetValueOrDefault(rootType, result.Json);
                SourceSchema.ScrollToHome();
                SampleJson.ScrollToHome();
                SampleJson.IsReadOnly = false;
                SaveSourceSchemaButton.IsEnabled = true;
                SetCSharpWorkspaceStatus($"Schema and sample generated for {rootType}.");
                SampleJsonChanged(SampleJson, EventArgs.Empty);
            },
            error => SetCSharpWorkspaceStatus(error.Message, isError: true));
    }

    /// <summary>Validates edited sample JSON and displays any error in the shared workspace footer.</summary>
    private async void SampleJsonChanged(object sender, EventArgs args)
    {
        if (!viewReady || displayedCSharpRoot is null || SampleJson.IsReadOnly)
        {
            return;
        }

        sampleValidation.Cancel();
        SaveSampleJsonButton.IsEnabled = false;
        var text = SampleJson.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            SetCSharpWorkspaceStatus("Enter sample JSON before saving.");
            return;
        }

        if (text.Length <= MaxEditorCharacters && string.Equals(text, generatedSample, StringComparison.Ordinal))
        {
            ShowValidSampleJson();
            return;
        }

        await sampleValidation.RunAsync(
            () =>
            {
                ValidateJsonForExport(text);
                return true;
            },
            _ => ShowValidSampleJson(),
            error => SetCSharpWorkspaceStatus($"{SampleJsonErrorPrefix}{error.Message}", isError: true),
            TypingDelay);
    }

    /// <summary>Enables export for valid JSON and clears a previous sample validation error.</summary>
    private void ShowValidSampleJson()
    {
        SaveSampleJsonButton.IsEnabled = true;
        if (CSharpSourceStatus.Text.StartsWith(SampleJsonErrorPrefix, StringComparison.Ordinal) ||
            CSharpSourceStatus.Text == "Enter sample JSON before saving.")
        {
            SetCSharpWorkspaceStatus("Sample JSON is valid.");
        }
    }

    /// <summary>Gets whether the generated sample or a cached sample draft has been edited.</summary>
    private bool HasEditedCSharpSample => sampleDrafts.Count > 0 || displayedCSharpRoot is not null && SampleJson.Text != generatedSample;

    /// <summary>Remembers user changes to the sample for the current root type.</summary>
    private void PreserveEditedSample()
    {
        if (displayedCSharpRoot is { } root && SampleJson.Text != generatedSample)
        {
            sampleDrafts[root] = SampleJson.Text;
        }
    }

    /// <summary>Clears stale C# outputs and their export commands.</summary>
    private void ResetCSharpPreview()
    {
        sampleValidation.Cancel();
        displayedCSharpRoot = null;
        generatedSample = null;
        if (SourceSchema.Document.TextLength > 0)
        {
            SourceSchema.Clear();
        }

        if (SampleJson.Document.TextLength > 0)
        {
            SampleJson.Clear();
        }

        SampleJson.IsReadOnly = true;
        SaveSourceSchemaButton.IsEnabled = false;
        SaveSampleJsonButton.IsEnabled = false;
    }

    /// <summary>Displays the current status unless a native file import owns that status.</summary>
    private void SetCSharpWorkspaceStatus(string message, bool isError = false)
    {
        if (!loadingSources)
        {
            SetStatus(CSharpSourceStatus, message, isError);
        }
    }

    /// <summary>Stores source errors for navigation and refreshes the active file's inline annotations.</summary>
    private void SetCSharpProblems(IReadOnlyList<CSharpSourceDiagnostic> diagnostics, int errorCount = 0)
    {
        if (diagnostics.Count == 0 && csharpProblems.Length == 0)
        {
            return;
        }

        var fileNames = csharpFiles.ToDictionary(file => file.SourcePath, file => file.DisplayName, StringComparer.OrdinalIgnoreCase);
        csharpProblems = diagnostics.Select(diagnostic => new CSharpProblem(diagnostic,
            fileNames.GetValueOrDefault(diagnostic.SourcePath, "Workspace"))).ToArray();
        csharpErrorCount = errorCount;
        selectedCSharpProblemIndex = -1;
        NextCSharpErrorButton.IsEnabled = CanNavigateCSharpErrors;
        RefreshCSharpMarkers();
    }

    /// <summary>Gets whether navigation can show another error or jump to one in a source file.</summary>
    private bool CanNavigateCSharpErrors => !loadingSources &&
        (csharpProblems.Length > 1 || csharpProblems.Any(problem => problem.Diagnostic.SourcePath.Length > 0));

    /// <summary>Highlights only diagnostics that belong to the buffer displayed in the editor.</summary>
    private void RefreshCSharpMarkers()
    {
        var path = activeCSharpFile?.SourcePath;
        CSharpInput.SetDiagnostics(csharpProblems.Where(problem =>
            string.Equals(problem.Diagnostic.SourcePath, path, StringComparison.OrdinalIgnoreCase))
            .Select(problem => problem.Diagnostic).ToArray());
    }

    /// <summary>Reports one C# error with the total error count in the shared workspace footer.</summary>
    private void ReportCSharpProblem(CSharpProblem problem)
    {
        var errorCount = csharpErrorCount == 1 ? "1 C# error" : $"{csharpErrorCount} C# errors";
        SetCSharpWorkspaceStatus($"{errorCount}. {problem.Description}", isError: true);
    }

    /// <summary>Moves to the next source error from the toolbar command.</summary>
    private void NextCSharpError(object sender, RoutedEventArgs args) => SelectCSharpError(reverse: false);

    /// <summary>Handles F8 and Shift+F8 within the source workspace.</summary>
    private void CSharpWorkflowKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.F8 && NextCSharpErrorButton.IsEnabled && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            args.Handled = true;
            SelectCSharpError(reverse: Keyboard.Modifiers == ModifierKeys.Shift);
        }
    }

    /// <summary>Cycles through the available errors, wrapping at either end.</summary>
    private void SelectCSharpError(bool reverse)
    {
        if (!CanNavigateCSharpErrors)
        {
            return;
        }

        var count = csharpProblems.Length;
        selectedCSharpProblemIndex = selectedCSharpProblemIndex < 0 ? (reverse ? count - 1 : 0)
            : (selectedCSharpProblemIndex + (reverse ? -1 : 1) + count) % count;
        var problem = csharpProblems[selectedCSharpProblemIndex];
        NavigateToCSharpError(problem);
        ReportCSharpProblem(problem);
    }

    /// <summary>Opens the diagnostic's source buffer and moves the caret to its location.</summary>
    private void NavigateToCSharpError(CSharpProblem problem)
    {
        var file = csharpFiles.FirstOrDefault(source =>
            string.Equals(source.SourcePath, problem.Diagnostic.SourcePath, StringComparison.OrdinalIgnoreCase));
        if (file is not null)
        {
            CSharpFileList.SelectedItem = file;
            CSharpInput.GoTo(problem.Diagnostic);
        }
    }

    /// <summary>Associates a Roslyn source diagnostic with its display name in the workspace.</summary>
    /// <param name="Diagnostic">The source diagnostic.</param>
    /// <param name="FileName">The file label shown in the workspace footer.</param>
    private sealed record CSharpProblem(CSharpSourceDiagnostic Diagnostic, string FileName)
    {
        /// <summary>Gets the error code, message, and location shown to the user.</summary>
        public string Description => $"{FileName} (line {Diagnostic.Line}, column {Diagnostic.Column}) {Diagnostic.Code}{Environment.NewLine}{Diagnostic.Message}";
    }
}

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Briareus.Tools.JsonSchema;

/// <summary>Manages the in-memory source documents used by the C# workspace.</summary>
public partial class JsonSchemaView
{
    private readonly List<CSharpWorkspaceFile> csharpFiles = [];
    private CSharpWorkspaceFile? activeCSharpFile;
    private bool switchingCSharpFile;
    private bool loadingSources;

    /// <summary>Opens a blank C# draft and wires up the editor's caret indicator.</summary>
    private void InitializeCSharpWorkspace()
    {
        CSharpInput.TextArea.Caret.PositionChanged += CSharpCaretChanged;
        AddCSharpDraft();
        SetStatus(CSharpSourceStatus, "Type or paste a C# model, or add source files to get started.");
    }

    /// <summary>Creates a new editable C# draft in the workspace and focuses it.</summary>
    private void NewCSharpFile(object sender, RoutedEventArgs args)
    {
        if (loadingSources || csharpFiles.Count >= ToolFiles.MaxSourceFiles)
        {
            return;
        }

        AddCSharpDraft();
        CSharpInput.TextArea.Focus();
    }

    /// <summary>Adds an empty buffer with a filename that does not conflict with its neighbors.</summary>
    private void AddCSharpDraft()
    {
        var usedNames = csharpFiles.Select(file => file.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var suffix = 1;
        var name = "Model.cs";
        while (usedNames.Contains(name))
        {
            name = $"Model{++suffix}.cs";
        }

        var draft = new CSharpWorkspaceFile(name, "", isDraft: true);
        csharpFiles.Add(draft);
        RefreshCSharpFileSelector(draft);
    }

    /// <summary>Opens selected C# files as editable copies and preserves any buffers already open.</summary>
    private async void AddCSharpFiles(object sender, RoutedEventArgs args)
    {
        if (loadingSources)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Add C# source files",
            Filter = CSharpFilter,
            Multiselect = true,
            CheckFileExists = true
        };
        if (!ShowDialog(dialog))
        {
            return;
        }

        var replaceStarter = HasEmptyCSharpDraft;
        var existing = replaceStarter ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : CSharpSourceSnapshot();
        var selectedPaths = dialog.FileNames.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var newPaths = selectedPaths.Where(path => !existing.ContainsKey(path)).ToArray();
        if (newPaths.Length == 0)
        {
            CSharpFileList.SelectedItem = csharpFiles.First(file =>
                string.Equals(file.SourcePath, selectedPaths[0], StringComparison.OrdinalIgnoreCase));
            return;
        }

        loadingSources = true;
        UpdateCSharpFileActions();
        SetStatus(CSharpSourceStatus, "Reading C# source files…");

        try
        {
            var loaded = await ToolFiles.ReadSourcesAsync(newPaths, existing);
            if (replaceStarter)
            {
                csharpFiles.Clear();
            }

            csharpFiles.AddRange(newPaths.Select(path => new CSharpWorkspaceFile(path, loaded[path], isDraft: false)));
            var selectedFile = csharpFiles.First(file => string.Equals(file.SourcePath, selectedPaths[0], StringComparison.OrdinalIgnoreCase));
            RefreshCSharpFileSelector(selectedFile);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            SetStatus(CSharpSourceStatus, exception.Message, isError: true);
            return;
        }
        finally
        {
            loadingSources = false;
            UpdateCSharpFileActions();
        }

        await RefreshCSharpAnalysisAsync();
    }

    /// <summary>Resets the workspace after confirming the loss of any unsaved source or sample edits.</summary>
    private async void ClearCSharpFiles(object sender, RoutedEventArgs args)
    {
        if (loadingSources)
        {
            return;
        }

        if (csharpFiles.Any(file => file.HasUnsavedChanges) || HasEditedCSharpSample)
        {
            var decision = MessageBox.Show("Discard the source and sample edits in this workspace?", "Clear C# workspace",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (decision != MessageBoxResult.Yes)
            {
                return;
            }
        }

        ResetCSharpPreview();
        sampleDrafts.Clear();
        csharpFiles.Clear();
        AddCSharpDraft();
        await RefreshCSharpAnalysisAsync();
    }

    /// <summary>Saves the active source to a user-selected C# file.</summary>
    private async void SaveCSharpSource(object sender, RoutedEventArgs args)
    {
        if (loadingSources || activeCSharpFile is not { } file)
        {
            return;
        }

        var content = file.Buffer.Text;
        var saved = await SaveEditorAsync(SaveCSharpSourceButton, CSharpInput, CSharpSourceStatus,
            CSharpFilter, file.FileName, "cs", "C# source");
        if (saved && string.Equals(file.Buffer.Text, content, StringComparison.Ordinal))
        {
            file.Buffer.UndoStack.MarkAsOriginalFile();
        }
    }

    /// <summary>Swaps the source buffer when the user chooses a file.</summary>
    private void CSharpFileChanged(object sender, SelectionChangedEventArgs args)
    {
        if (viewReady && CSharpFileList.SelectedItem is CSharpWorkspaceFile file)
        {
            SelectCSharpFile(file);
        }
    }

    /// <summary>Checks the latest set of source buffers after a text edit.</summary>
    private async void CSharpInputChanged(object sender, EventArgs args)
    {
        if (viewReady && !switchingCSharpFile && !loadingSources && activeCSharpFile is not null)
        {
            UpdateCSharpFileActions();
            await RefreshCSharpAnalysisAsync(TypingDelay);
        }
    }

    /// <summary>Updates the source editor's line and column indicator.</summary>
    private void CSharpCaretChanged(object? sender, EventArgs args)
    {
        var caret = CSharpInput.TextArea.Caret;
        CSharpCaretPosition.Text = $"Ln {caret.Line}, Col {caret.Column}";
    }

    /// <summary>Shows all source files and selects the requested editor buffer.</summary>
    private void RefreshCSharpFileSelector(CSharpWorkspaceFile selected)
    {
        var duplicateNames = csharpFiles.GroupBy(file => file.FileName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in csharpFiles)
        {
            file.DisplayName = duplicateNames.Contains(file.FileName) ? file.SourcePath : file.FileName;
        }

        CSharpFileList.ItemsSource = csharpFiles.ToArray();
        CSharpFileList.SelectedItem = selected;
        SelectCSharpFile(selected);
        CSharpFileCount.Text = csharpFiles.Count == 1 ? "1 file" : $"{csharpFiles.Count} files";
        CSharpFileCount.ToolTip = string.Join(Environment.NewLine, csharpFiles.Select(file => file.SourcePath));
    }

    /// <summary>Restores a selected buffer and caret without treating a file switch as a text edit.</summary>
    private void SelectCSharpFile(CSharpWorkspaceFile file)
    {
        if (activeCSharpFile == file)
        {
            return;
        }

        if (activeCSharpFile is { } previous)
        {
            previous.CaretOffset = CSharpInput.CaretOffset;
        }

        switchingCSharpFile = true;
        try
        {
            activeCSharpFile = file;
            CSharpInput.Document = file.Buffer;
            CSharpInput.CaretOffset = Math.Min(file.CaretOffset, file.Buffer.TextLength);
            CSharpInput.ScrollToLine(CSharpInput.TextArea.Caret.Line);
        }
        finally
        {
            switchingCSharpFile = false;
        }

        CSharpFileList.ToolTip = file.IsDraft ? $"Select a C# source. Current draft is {file.FileName}." : file.SourcePath;
        UpdateCSharpFileActions();
        RefreshCSharpMarkers();
        CSharpCaretChanged(CSharpInput, EventArgs.Empty);
    }

    /// <summary>Applies the source controls' availability while editing or loading files.</summary>
    private void UpdateCSharpFileActions()
    {
        CSharpInput.IsReadOnly = loadingSources;
        CSharpFileList.IsEnabled = !loadingSources;
        AddCSharpFilesButton.IsEnabled = !loadingSources;
        NewCSharpFileButton.IsEnabled = !loadingSources && csharpFiles.Count < ToolFiles.MaxSourceFiles;
        ClearCSharpFilesButton.IsEnabled = !loadingSources && !HasEmptyCSharpDraft;
        SaveCSharpSourceButton.IsEnabled = !loadingSources && !string.IsNullOrWhiteSpace(activeCSharpFile?.Buffer.Text);
        CSharpRootType.IsEnabled = !loadingSources && CSharpRootType.HasItems;
        NextCSharpErrorButton.IsEnabled = !loadingSources && csharpProblems.Any(problem => problem.Diagnostic.SourcePath.Length > 0);
    }

    /// <summary>Gets whether the workspace can replace its unused starter draft with an imported source.</summary>
    private bool HasEmptyCSharpDraft => csharpFiles is [{ IsDraft: true, HasUnsavedChanges: false, Buffer.TextLength: 0 }];

    /// <summary>Captures independent source strings for background analysis or atomic imports.</summary>
    private Dictionary<string, string> CSharpSourceSnapshot() =>
        csharpFiles.ToDictionary(file => file.SourcePath, file => file.Buffer.Text, StringComparer.OrdinalIgnoreCase);
}

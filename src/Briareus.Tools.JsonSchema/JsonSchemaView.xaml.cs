using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Briareus.JsonSchema.Core;
using Microsoft.Win32;

namespace Briareus.Tools.JsonSchema;

/// <summary>Coordinates editor state, native file dialogs, and the three conversion workflows.</summary>
public partial class JsonSchemaView : UserControl
{
    private const string JsonFilter = "JSON files (*.json)|*.json|All files (*.*)|*.*";
    private const string SchemaFilter = "JSON Schema files (*.schema.json;*.json)|*.schema.json;*.json|All files (*.*)|*.*";
    private const string CSharpFilter = "C# source files (*.cs)|*.cs";
    private const int MaxEditorCharacters = 4 * 1024 * 1024;
    private static readonly TimeSpan TypingDelay = TimeSpan.FromMilliseconds(320);

    private readonly LatestComputation jsonInference = new();
    private readonly LatestComputation schemaConversion = new();
    private readonly LatestComputation csharpProjection = new();
    private readonly Dictionary<string, string> sampleDrafts = new(StringComparer.Ordinal);
    private readonly HashSet<Button> saving = [];

    private IReadOnlyDictionary<string, string> csharpSources = new Dictionary<string, string>();
    private string? displayedCSharpRoot;
    private string? generatedSample;
    private bool loadingSources;
    private bool viewReady;

    /// <summary>Initializes the editors and workflow controls.</summary>
    public JsonSchemaView()
    {
        InitializeComponent();
        viewReady = true;
    }

    /// <summary>Loads a JSON file into the inference editor.</summary>
    private async void OpenJson(object sender, RoutedEventArgs args) =>
        await OpenEditorInputAsync(OpenJsonButton, JsonInput, InferStatus, JsonFilter, "Open JSON");

    /// <summary>Loads a schema file into the C# generation editor.</summary>
    private async void OpenSchema(object sender, RoutedEventArgs args) =>
        await OpenEditorInputAsync(OpenSchemaButton, SchemaInput, SchemaSourceStatus, SchemaFilter, "Open JSON Schema");

    /// <summary>Updates the inferred schema and JSON save availability as the source changes.</summary>
    private async void JsonInputChanged(object sender, EventArgs args)
    {
        if (!viewReady)
        {
            return;
        }

        SaveInputJsonButton.IsEnabled = !string.IsNullOrWhiteSpace(JsonInput.Text);
        await UpdateEditorOutputAsync(
            JsonInput.Text, InferredSchema, SaveInferredSchemaButton, InferStatus, jsonInference,
            JsonSchemaOperations.Infer,
            "Open a JSON file or start typing to infer a schema.",
            "Inferring JSON Schema…", "JSON Schema generated.");
    }

    /// <summary>Regenerates the read-only C# preview when the source schema changes.</summary>
    private async void SchemaInputChanged(object sender, EventArgs args)
    {
        if (!viewReady)
        {
            return;
        }

        await UpdateEditorOutputAsync(
            SchemaInput.Text, GeneratedCSharp, SaveCSharpButton, SchemaSourceStatus, schemaConversion,
            JsonSchemaOperations.ToCSharp,
            "Open a JSON Schema file or start typing to generate C#.",
            "Generating C#…", "C# generated.");
    }

    /// <summary>Reads C# files, discovers root model types, and refreshes the selected model.</summary>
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

        loadingSources = true;
        AddCSharpFilesButton.IsEnabled = false;
        ClearCSharpFilesButton.IsEnabled = false;
        CSharpRootType.IsEnabled = false;
        var loadedSuccessfully = false;
        SetStatus(CSharpSourceStatus, "Reading C# source files…");

        try
        {
            var incomingSources = await ToolFiles.ReadSourcesAsync(dialog.FileNames, csharpSources);
            var types = await Task.Run(() => JsonSchemaOperations.ListCSharpTypes(incomingSources));
            var previousRoot = CSharpRootType.SelectedItem as string;
            csharpSources = incomingSources;
            CSharpRootType.ItemsSource = types;
            CSharpRootType.SelectedItem = previousRoot is not null && types.Contains(previousRoot, StringComparer.Ordinal)
                ? previousRoot
                : types.FirstOrDefault();
            CSharpFileCount.Text = csharpSources.Count == 1 ? "1 file" : $"{csharpSources.Count} files";
            CSharpFileCount.ToolTip = string.Join(Environment.NewLine, csharpSources.Keys);
            loadedSuccessfully = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetStatus(CSharpSourceStatus, exception.Message, isError: true);
        }
        finally
        {
            loadingSources = false;
            AddCSharpFilesButton.IsEnabled = true;
            ClearCSharpFilesButton.IsEnabled = csharpSources.Count > 0;
            CSharpRootType.IsEnabled = CSharpRootType.HasItems;
        }

        if (loadedSuccessfully)
        {
            await UpdateCSharpProjectionAsync();
        }
    }

    /// <summary>Resets the selected source files, type selector, and generated views.</summary>
    private void ClearCSharpFiles(object sender, RoutedEventArgs args)
    {
        csharpProjection.Cancel();
        csharpSources = new Dictionary<string, string>();
        sampleDrafts.Clear();
        ResetCSharpPreview();
        loadingSources = true;
        CSharpRootType.ItemsSource = null;
        loadingSources = false;
        CSharpRootType.IsEnabled = false;
        ClearCSharpFilesButton.IsEnabled = false;
        CSharpFileCount.Text = "0 files";
        CSharpFileCount.ToolTip = "No source files are currently loaded.";
        SetStatus(CSharpSourceStatus, "Add C# files to discover model types.");
    }

    /// <summary>Recalculates the schema and sample when the user selects a model type.</summary>
    private async void CSharpRootTypeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (viewReady && !loadingSources)
        {
            await UpdateCSharpProjectionAsync();
        }
    }

    /// <summary>Keeps the sample export command in sync with the editor.</summary>
    private void SampleJsonChanged(object sender, EventArgs args)
    {
        if (viewReady)
        {
            SaveSampleJsonButton.IsEnabled = displayedCSharpRoot is not null && !string.IsNullOrWhiteSpace(SampleJson.Text);
        }
    }

    /// <summary>Exports the source JSON if it parses successfully.</summary>
    private async void SaveInputJson(object sender, RoutedEventArgs args) =>
        await SaveEditorAsync(
            SaveInputJsonButton, JsonInput, InferStatus, JsonFilter, "document.json", "json", "JSON", validateJson: true);

    /// <summary>Exports the schema inferred from JSON.</summary>
    private async void SaveInferredSchema(object sender, RoutedEventArgs args) =>
        await SaveEditorAsync(
            SaveInferredSchemaButton, InferredSchema, InferStatus, SchemaFilter, "document.schema.json", "json", "Schema");

    /// <summary>Exports the schema generated from C# source.</summary>
    private async void SaveSourceSchema(object sender, RoutedEventArgs args) =>
        await SaveEditorAsync(
            SaveSourceSchemaButton, SourceSchema, CSharpSourceStatus, SchemaFilter, "model.schema.json", "json", "Schema");

    /// <summary>Exports the edited sample JSON if it parses successfully.</summary>
    private async void SaveSampleJson(object sender, RoutedEventArgs args) =>
        await SaveEditorAsync(
            SaveSampleJsonButton, SampleJson, CSharpSourceStatus, JsonFilter, "sample.json", "json", "JSON", validateJson: true);

    /// <summary>Exports the generated C# source file.</summary>
    private async void SaveCSharp(object sender, RoutedEventArgs args) =>
        await SaveEditorAsync(
            SaveCSharpButton, GeneratedCSharp, SchemaSourceStatus, CSharpFilter, "GeneratedModels.cs", "cs", "C#");

    /// <summary>Replaces an editable document with text from the user's selected file.</summary>
    private async Task OpenEditorInputAsync(Button command, CodeEditor editor, TextBlock status, string filter, string title)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        if (!ShowDialog(dialog))
        {
            return;
        }

        var previousReadOnly = editor.IsReadOnly;
        editor.IsReadOnly = true;
        command.IsEnabled = false;

        try
        {
            editor.Text = await ToolFiles.ReadTextAsync(dialog.FileName);
            editor.ScrollToHome();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            SetStatus(status, exception.Message, isError: true);
        }
        finally
        {
            command.IsEnabled = true;
            editor.IsReadOnly = previousReadOnly;
        }
    }

    /// <summary>Updates a derived editor with the latest successful conversion of its source text.</summary>
    private static async Task UpdateEditorOutputAsync(
        string text,
        CodeEditor output,
        Button save,
        TextBlock status,
        LatestComputation computation,
        Func<string, string> convert,
        string emptyMessage,
        string workingMessage,
        string successMessage)
    {
        computation.Cancel();
        if (output.Document.TextLength > 0)
        {
            output.Clear();
        }

        save.IsEnabled = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            SetStatus(status, emptyMessage);
            return;
        }

        if (text.Length > MaxEditorCharacters)
        {
            SetStatus(status, "The input exceeds the four million character limit.", isError: true);
            return;
        }

        SetStatus(status, workingMessage);
        await computation.RunAsync(
            () => convert(text),
            result =>
            {
                output.Text = result;
                output.ScrollToHome();
                save.IsEnabled = true;
                SetStatus(status, successMessage);
            },
            error => SetStatus(status, error.Message, isError: true),
            TypingDelay);
    }

    /// <summary>Rebuilds the C# outputs and restores any edited sample for the selected type.</summary>
    private async Task UpdateCSharpProjectionAsync()
    {
        if (displayedCSharpRoot is { } previousRoot && SampleJson.Text != generatedSample)
        {
            sampleDrafts[previousRoot] = SampleJson.Text;
        }

        csharpProjection.Cancel();
        ResetCSharpPreview();
        if (CSharpRootType.SelectedItem is not string rootType)
        {
            SetStatus(CSharpSourceStatus, "No root model types were found in the selected files.");
            return;
        }

        SetStatus(CSharpSourceStatus, $"Generating schema and JSON for {rootType}…");
        var sources = csharpSources;
        await csharpProjection.RunAsync(
            () => JsonSchemaOperations.FromCSharp(sources, rootType),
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
                SampleJsonChanged(SampleJson, EventArgs.Empty);
                SetCSharpProjectionStatus($"Schema and sample generated for {rootType}.");
            },
            error => SetCSharpProjectionStatus(error.Message, isError: true));
    }

    /// <summary>Applies a projection status unless an import currently owns the status display.</summary>
    private void SetCSharpProjectionStatus(string message, bool isError = false)
    {
        if (!loadingSources)
        {
            SetStatus(CSharpSourceStatus, message, isError);
        }
    }

    /// <summary>Clears C# previews prior to a new projection.</summary>
    private void ResetCSharpPreview()
    {
        displayedCSharpRoot = null;
        generatedSample = null;
        SourceSchema.Clear();
        SampleJson.Clear();
        SampleJson.IsReadOnly = true;
        SaveSourceSchemaButton.IsEnabled = false;
        SaveSampleJsonButton.IsEnabled = false;
    }

    /// <summary>Validates a snapshot when needed and saves it through a native Save As dialog.</summary>
    private async Task SaveEditorAsync(
        Button command,
        CodeEditor editor,
        TextBlock status,
        string filter,
        string suggestedName,
        string extension,
        string description,
        bool validateJson = false)
    {
        var text = editor.Text;
        if (string.IsNullOrWhiteSpace(text) || !saving.Add(command))
        {
            return;
        }

        try
        {
            if (validateJson)
            {
                ValidateJsonForExport(text);
            }

            var dialog = new SaveFileDialog
            {
                Title = $"Save {description}",
                Filter = filter,
                FileName = suggestedName,
                DefaultExt = extension,
                AddExtension = true,
                OverwritePrompt = true
            };
            if (!ShowDialog(dialog))
            {
                return;
            }

            await ToolFiles.SaveTextAsync(dialog.FileName, text);
            if (string.Equals(editor.Text, text, StringComparison.Ordinal))
            {
                SetStatus(status, $"{description} saved to {Path.GetFileName(dialog.FileName)}.");
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            SetStatus(status, exception.Message, isError: true);
        }
        finally
        {
            saving.Remove(command);
        }
    }

    /// <summary>Checks that an editable export contains valid JSON within the input limit.</summary>
    private static void ValidateJsonForExport(string text)
    {
        if (text.Length > MaxEditorCharacters)
        {
            throw new IOException("The input exceeds the four million character limit.");
        }

        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 128 });
    }

    /// <summary>Shows a native dialog owned by the workspace window.</summary>
    private bool ShowDialog(CommonItemDialog dialog)
    {
        dialog.DefaultDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var owner = Window.GetWindow(this);
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true;
    }

    /// <summary>Displays and announces a conversion or file operation status.</summary>
    private static void SetStatus(TextBlock status, string message, bool isError = false)
    {
        status.SetResourceReference(ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        if (status.Text == message)
        {
            return;
        }

        status.Text = message;
        UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}

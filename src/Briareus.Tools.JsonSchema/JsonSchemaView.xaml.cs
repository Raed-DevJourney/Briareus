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

    private readonly LatestComputation schemaConversion = new();
    private readonly HashSet<Button> saving = [];

    private bool viewReady;

    /// <summary>Initializes the editors and workflow controls.</summary>
    public JsonSchemaView()
    {
        InitializeComponent();
        JsonInput.TextArea.Caret.PositionChanged += JsonCaretChanged;
        viewReady = true;
        InitializeCSharpWorkspace();
    }

    /// <summary>Loads a JSON file into the inference editor.</summary>
    private async void OpenJson(object sender, RoutedEventArgs args) =>
        await OpenEditorInputAsync(OpenJsonButton, JsonInput, InferStatus, JsonFilter, "Open JSON");

    /// <summary>Loads a schema file into the C# generation editor.</summary>
    private async void OpenSchema(object sender, RoutedEventArgs args) =>
        await OpenEditorInputAsync(OpenSchemaButton, SchemaInput, SchemaSourceStatus, SchemaFilter, "Open JSON Schema");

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

    /// <summary>Validates a snapshot when needed and saves it through a native Save As dialog.</summary>
    /// <returns>Whether the snapshot was saved successfully.</returns>
    private async Task<bool> SaveEditorAsync(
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
            return false;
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
                return false;
            }

            await ToolFiles.SaveTextAsync(dialog.FileName, text);
            if (string.Equals(editor.Text, text, StringComparison.Ordinal))
            {
                SetStatus(status, $"{description} saved to {Path.GetFileName(dialog.FileName)}.");
            }

            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            SetStatus(status, exception.Message, isError: true);
            return false;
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
        if (status.Parent is ScrollViewer viewport)
        {
            viewport.ScrollToTop();
        }

        UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}

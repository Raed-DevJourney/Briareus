using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Briareus.JsonSchema.Core;

namespace Briareus.Tools.JsonSchema;

/// <summary>Coordinates validation, formatting, and diagnostics for the JSON example editor.</summary>
public partial class JsonSchemaView
{
    private readonly LatestComputation jsonInference = new();
    private JsonEditorDiagnostic? currentDiagnostic;
    private bool applyingFormat;

    /// <summary>Schedules validation and automatic formatting for the latest user edit.</summary>
    private async void JsonInputChanged(object sender, EventArgs args)
    {
        if (viewReady && !applyingFormat)
        {
            await AnalyzeJsonAsync(JsonInput.IsAutomaticFormatCandidate, TypingDelay);
        }
    }

    /// <summary>Formats the current document when the user enables automatic formatting again.</summary>
    private async void AutoFormatEnabled(object sender, RoutedEventArgs args)
    {
        if (viewReady && !JsonInput.IsReadOnly)
        {
            await AnalyzeJsonAsync(allowAutomaticFormatting: true);
        }
    }

    /// <summary>Formats a valid document on demand, even when automatic formatting is off.</summary>
    private async void FormatJson(object sender, RoutedEventArgs args) =>
        await FormatJsonAsync();

    /// <summary>Opens the current inferred schema in the C# workflow as an undoable edit.</summary>
    private void ConvertInferredSchema(object sender, RoutedEventArgs args)
    {
        if (!SaveInferredSchemaButton.IsEnabled)
        {
            return;
        }

        if (SchemaInput.IsReadOnly)
        {
            SetStatus(InferStatus, "Wait for the JSON Schema file to finish opening before generating C#.");
            return;
        }

        SchemaSourceTab.IsSelected = true;
        var schema = InferredSchema.Text;
        if (!string.Equals(SchemaInput.Text, schema, StringComparison.Ordinal))
        {
            SchemaInput.Document.Replace(0, SchemaInput.Document.TextLength, schema);
            SchemaInput.ScrollToHome();
        }

        _ = Dispatcher.InvokeAsync(() =>
        {
            if (SchemaSourceTab.IsSelected)
            {
                SchemaInput.TextArea.Focus();
            }
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Handles the JSON editor's format and error-navigation shortcuts.</summary>
    private async void JsonWorkflowKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.F && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            args.Handled = true;
            await FormatJsonAsync();
        }
        else if (args.Key == Key.F8 && Keyboard.Modifiers == ModifierKeys.None && currentDiagnostic is not null)
        {
            args.Handled = true;
            NavigateToJsonError();
        }
    }

    /// <summary>Requests formatting while the example editor is available for changes.</summary>
    private Task FormatJsonAsync() => JsonInput.IsReadOnly ? Task.CompletedTask : AnalyzeJsonAsync(forceFormatting: true);

    /// <summary>Moves the caret to the error reported for the current document.</summary>
    private void GoToJsonError(object sender, RoutedEventArgs args) => NavigateToJsonError();

    /// <summary>Focuses the source document at its active syntax diagnostic.</summary>
    private void NavigateToJsonError()
    {
        if (currentDiagnostic is { } diagnostic)
        {
            JsonInput.GoTo(diagnostic);
        }
    }

    /// <summary>Updates the editor header's current caret position.</summary>
    private void JsonCaretChanged(object? sender, EventArgs args)
    {
        var caret = JsonInput.TextArea.Caret;
        JsonCaretPosition.Text = $"Ln {caret.Line}, Col {caret.Column}";
    }

    /// <summary>Runs strict parsing, formatting, and schema inference away from the UI dispatcher.</summary>
    private async Task AnalyzeJsonAsync(bool allowAutomaticFormatting = false, TimeSpan debounce = default, bool forceFormatting = false)
    {
        jsonInference.Cancel();
        SetJsonDiagnostic(null);
        SaveInputJsonButton.IsEnabled = false;
        SaveInferredSchemaButton.IsEnabled = false;

        var length = JsonInput.Document.TextLength;
        FormatJsonButton.IsEnabled = length is > 0 and <= JsonEditorOperations.MaximumDocumentLength;
        if (length > JsonEditorOperations.MaximumDocumentLength)
        {
            InferredSchema.Clear();
            SetStatus(InferStatus, "The input exceeds the four million character limit.", isError: true);
            return;
        }

        var snapshot = JsonInput.Text;
        if (snapshot.AsSpan().Trim([' ', '\t', '\r', '\n']).IsEmpty)
        {
            InferredSchema.Clear();
            FormatJsonButton.IsEnabled = false;
            SetStatus(InferStatus, "Open, paste, or type JSON to generate its schema.");
            return;
        }

        SetStatus(InferStatus, "Checking JSON…");
        await jsonInference.RunAsync(
            () => JsonEditorOperations.Analyze(snapshot),
            result => PresentJsonAnalysis(snapshot, result, allowAutomaticFormatting, forceFormatting),
            error =>
            {
                InferredSchema.Clear();
                SetStatus(InferStatus, error.Message, isError: true);
            },
            debounce);
    }

    /// <summary>Reflects the current analysis and applies formatting without generating another validation request.</summary>
    private void PresentJsonAnalysis(string snapshot, JsonEditorAnalysis result, bool allowAutomaticFormatting, bool forceFormatting)
    {
        if (!string.Equals(JsonInput.Text, snapshot, StringComparison.Ordinal))
        {
            return;
        }

        if (result.Diagnostic is { } diagnostic)
        {
            InferredSchema.Clear();
            SetJsonDiagnostic(diagnostic);
            SetStatus(InferStatus, $"Line {diagnostic.Line}, column {diagnostic.Column}: {diagnostic.Message}", isError: true);
            return;
        }

        var shouldFormat = !JsonInput.IsReadOnly && (forceFormatting || allowAutomaticFormatting && AutoFormatJson.IsChecked == true);
        if (shouldFormat && result.FormattedJson is { } formatted && !string.Equals(snapshot, formatted, StringComparison.Ordinal))
        {
            applyingFormat = true;
            try
            {
                JsonInput.ApplyFormat(snapshot, formatted);
            }
            finally
            {
                applyingFormat = false;
            }
        }

        if (result.Schema is { } schema && !string.Equals(InferredSchema.Text, schema, StringComparison.Ordinal))
        {
            InferredSchema.Text = schema;
            InferredSchema.ScrollToHome();
        }

        SaveInputJsonButton.IsEnabled = result.Schema is not null;
        SaveInferredSchemaButton.IsEnabled = result.Schema is not null;
        SetStatus(InferStatus, shouldFormat && result.FormattedJson is null
            ? "JSON is valid. The formatted document would exceed the editor limit."
            : "JSON is valid. Schema generated.");
    }

    /// <summary>Updates the inline marker and the keyboard-accessible error navigation action.</summary>
    private void SetJsonDiagnostic(JsonEditorDiagnostic? diagnostic)
    {
        if (currentDiagnostic == diagnostic)
        {
            return;
        }

        currentDiagnostic = diagnostic;
        JsonInput.SetDiagnostic(diagnostic);
        GoToJsonErrorButton.Visibility = diagnostic is null ? Visibility.Collapsed : Visibility.Visible;
    }
}

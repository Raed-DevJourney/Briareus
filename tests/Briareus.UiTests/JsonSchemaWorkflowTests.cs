using System.Text.Json;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.UIA3;
using Xunit;

namespace Briareus.UiTests;

/// <summary>Exercises the packaged tool in the running WPF application via Windows UI Automation.</summary>
public sealed class JsonSchemaWorkflowTests
{
    private static readonly TimeSpan DialogTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Checks that startup hands off to the real tool window and dismisses the splash.</summary>
    [DesktopFact]
    public void Startup_OpensTheToolShellAndDismissesTheSplash()
    {
        WithApp((window, _) =>
        {
            Assert.Equal("Briareus", window.Title);
            Assert.True(Find(window, "JsonToSchemaTab").IsEnabled);

            var desktop = window.Automation.GetDesktop();
            WaitFor(() => desktop.FindFirstChild(condition => condition.ByProcessId(window.Properties.ProcessId.Value)
                .And(condition.ByAutomationId("BriareusSplash"))) is null, "Startup splash dismissed");
        });
    }

    /// <summary>Checks automatic formatting, syntax diagnostics, and recovery after correcting JSON.</summary>
    [DesktopFact]
    public void JsonEditor_AutoFormatsAndReportsSyntaxErrors()
    {
        WithApp((window, _) =>
        {
            const string compact = """{"ticket_id":42,"done":true}""";
            const string formatted = """
                {
                  "ticket_id": 42,
                  "done": true
                }
                """;
            const string malformed = "{\n  \"ticket_id\": }\n";

            Find(window, "JsonToSchemaTab").AsTabItem().Select();
            var input = Find(window, "JsonInput").Patterns.Value.Pattern;
            var schema = Find(window, "InferredSchema").Patterns.Value.Pattern;
            var status = Find(window, "InferStatus");
            var saveSchema = Find(window, "SaveInferredSchemaButton");

            input.SetValue(compact);
            WaitFor(() => EditorLines(input.Value.Value) == formatted, "JSON input automatically indented by two spaces");
            WaitFor(() => saveSchema.IsEnabled && schema.Value.Value.Contains("ticket_id", StringComparison.Ordinal),
                "Schema generated for auto-formatted JSON");

            input.SetValue(malformed);
            WaitFor(() => status.Name.Contains("Line 2, column 16", StringComparison.OrdinalIgnoreCase),
                "JSON diagnostic reports the position of the missing value");
            var goToError = Find(window, "GoToJsonErrorButton").AsButton();
            Assert.True(goToError.IsEnabled);
            goToError.Invoke();
            Assert.Equal(malformed, input.Value.Value);
            Assert.False(saveSchema.IsEnabled);

            input.SetValue("""{"resolved":true}""");
            WaitFor(() => saveSchema.IsEnabled && schema.Value.Value.Contains("resolved", StringComparison.Ordinal),
                "Schema regenerated after fixing the malformed draft");
            Assert.DoesNotContain("Line 2, column 16", status.Name, StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>Checks that disabling automatic formatting keeps the draft and still permits manual formatting.</summary>
    [DesktopFact]
    public void JsonEditor_OffersManualFormattingWhenAutomaticFormattingIsOff()
    {
        WithApp((window, _) =>
        {
            const string compact = """{"ticket_id":42}""";
            const string formatted = """
                {
                  "ticket_id": 42
                }
                """;

            Find(window, "JsonToSchemaTab").AsTabItem().Select();
            var autoFormat = Find(window, "AutoFormatJson").AsCheckBox();
            var input = Find(window, "JsonInput").Patterns.Value.Pattern;
            var schema = Find(window, "InferredSchema").Patterns.Value.Pattern;

            Assert.Equal(ToggleState.On, autoFormat.ToggleState);
            autoFormat.Toggle();
            WaitFor(() => autoFormat.ToggleState == ToggleState.Off, "Auto-format disabled");
            input.SetValue(compact);
            WaitFor(() => schema.Value.Value.Contains("ticket_id", StringComparison.Ordinal),
                "Schema generated without changing the compact draft");
            Assert.Equal(compact, input.Value.Value);

            Find(window, "FormatJsonButton").AsButton().Invoke();
            WaitFor(() => EditorLines(input.Value.Value) == formatted, "Format JSON command indented the draft");
            Assert.Equal(ToggleState.Off, autoFormat.ToggleState);
        });
    }

    /// <summary>Checks conversion from a pasted schema and from the inferred schema in the same tool.</summary>
    [DesktopFact]
    public void SchemaToCSharp_ConvertsPastedAndInferredSchemas()
    {
        WithApp((window, _) =>
        {
            const string pastedSchema = """
                {
                  "title": "Invoice",
                  "type": "object",
                  "properties": {"invoice-id": {"type": "integer"}},
                  "required": ["invoice-id"]
                }
                """;
            const string json = """{"delivery_count":7}""";
            const string generatedProperty = "JsonPropertyName(\"delivery_count\")";

            var conversionTab = Find(window, "SchemaToCSharpTab").AsTabItem();
            conversionTab.Select();
            var schemaInput = Find(window, "SchemaInput").Patterns.Value.Pattern;
            Assert.False(schemaInput.IsReadOnly.Value);
            schemaInput.SetValue(pastedSchema);

            var pastedModel = Find(window, "GeneratedCSharp").Patterns.Value.Pattern;
            var saveModel = Find(window, "SaveCSharpButton");
            WaitFor(() => saveModel.IsEnabled && pastedModel.Value.Value.Contains("class Invoice", StringComparison.Ordinal),
                "C# generated for the pasted Invoice schema");
            Assert.True(pastedModel.IsReadOnly.Value);
            Assert.Contains("JsonPropertyName(\"invoice-id\")", pastedModel.Value.Value, StringComparison.Ordinal);

            Find(window, "JsonToSchemaTab").AsTabItem().Select();
            var convert = Find(window, "ConvertInferredSchemaButton").AsButton();
            var jsonInput = Find(window, "JsonInput").Patterns.Value.Pattern;
            Assert.False(convert.IsEnabled);
            jsonInput.SetValue(json);
            WaitFor(() => convert.IsEnabled, "Direct C# conversion enabled for a valid inferred schema");

            jsonInput.SetValue("{");
            WaitFor(() => !convert.IsEnabled, "Direct C# conversion disabled for an invalid JSON draft");
            jsonInput.SetValue(json);
            WaitFor(() => convert.IsEnabled, "Direct C# conversion re-enabled for the corrected draft");

            var inferredSchema = Find(window, "InferredSchema").Patterns.Value.Pattern.Value.Value;
            convert.Invoke();
            WaitFor(() => conversionTab.IsSelected, "Direct conversion opened the Schema to C# tab");

            var transferredSchema = Find(window, "SchemaInput").Patterns.Value.Pattern;
            Assert.Equal(inferredSchema, transferredSchema.Value.Value);

            var transferredModel = Find(window, "GeneratedCSharp").Patterns.Value.Pattern;
            var saveTransferredModel = Find(window, "SaveCSharpButton");
            WaitFor(() => saveTransferredModel.IsEnabled && transferredModel.Value.Value.Contains(generatedProperty, StringComparison.Ordinal),
                "C# generated for the transferred schema");
            Assert.True(transferredModel.IsReadOnly.Value);
            Assert.DoesNotContain("class Invoice", transferredModel.Value.Value, StringComparison.Ordinal);
        });
    }

    /// <summary>Checks generated output, read-only editor contracts, and both JSON file exports.</summary>
    [DesktopFact]
    public void JsonToSchema_GeneratesAndExports()
    {
        WithApp((window, directory) =>
        {
            const string sample = """{"ticket_id": 42, "done": true}""";
            Find(window, "JsonToSchemaTab").AsTabItem().Select();
            var input = Find(window, "JsonInput").Patterns.Value.Pattern;
            var output = Find(window, "InferredSchema").Patterns.Value.Pattern;
            Assert.False(input.IsReadOnly.Value);
            Assert.True(output.IsReadOnly.Value);

            input.SetValue(sample);
            WaitFor(() => output.Value.Value.Contains("ticket_id", StringComparison.Ordinal), "Inferred ticket schema");
            var jsonText = input.Value.Value;
            var schemaText = output.Value.Value;
            Assert.NotNull(Record.Exception(() => output.SetValue("{}")));
            Assert.Equal(schemaText, output.Value.Value);

            var jsonPath = Path.Combine(directory, "ticket.json");
            ChooseFile(window, "SaveInputJsonButton", jsonPath);
            Assert.Equal(jsonText, File.ReadAllText(jsonPath));

            var schemaPath = Path.Combine(directory, "ticket.schema.json");
            ChooseFile(window, "SaveInferredSchemaButton", schemaPath);
            using var schema = JsonDocument.Parse(File.ReadAllText(schemaPath));
            Assert.Equal("integer", schema.RootElement.GetProperty("properties").GetProperty("ticket_id").GetProperty("type").GetString());

            input.SetValue("{");
            WaitFor(() => !Find(window, "SaveInferredSchemaButton").IsEnabled, "Stale schema export disabled");

            ChooseFile(window, "OpenJsonButton", jsonPath);
            WaitFor(() => output.Value.Value.Contains("ticket_id", StringComparison.Ordinal), "Schema regenerated from a file");
        });
    }

    /// <summary>Checks live generation, syntax error navigation, and regeneration after fixing source.</summary>
    [DesktopFact]
    public void CSharpEditor_GeneratesSchemaAndRecoversFromSyntaxError()
    {
        WithApp((window, _) =>
        {
            const string source = """
                using System.Text.Json.Serialization;

                public class Ticket
                {
                    [JsonPropertyName("ticket_id")]
                    public int Id { get; init; }
                }
                """;
            const string malformed = "public class Ticket\n{";

            Find(window, "CSharpToSchemaTab").AsTabItem().Select();
            var input = Find(window, "CSharpInput").Patterns.Value.Pattern;
            var schema = Find(window, "SourceSchema").Patterns.Value.Pattern;
            var sample = Find(window, "SampleJson").Patterns.Value.Pattern;
            var saveSchema = Find(window, "SaveSourceSchemaButton");
            var saveSample = Find(window, "SaveSampleJsonButton");
            var nextError = Find(window, "NextCSharpErrorButton").AsButton();

            Assert.False(input.IsReadOnly.Value);
            Assert.True(schema.IsReadOnly.Value);

            input.SetValue(source);
            WaitFor(() => saveSchema.IsEnabled && saveSample.IsEnabled &&
                schema.Value.Value.Contains("ticket_id", StringComparison.Ordinal) &&
                sample.Value.Value.Contains("ticket_id", StringComparison.Ordinal),
                "Typed C# generated a schema and editable JSON sample");
            Assert.False(sample.IsReadOnly.Value);

            input.SetValue(malformed);
            WaitFor(() => nextError.IsEnabled && !saveSchema.IsEnabled && !saveSample.IsEnabled &&
                schema.Value.Value.Length == 0 && sample.Value.Value.Length == 0,
                "Syntax errors cleared the old outputs and enabled error navigation");

            var problems = Find(window, "CSharpProblems").AsListBox();
            WaitFor(() => problems.Items.Any(item =>
                item.Name.Contains("CS1513", StringComparison.Ordinal) &&
                item.Name.Contains("Model.cs (line 2, column", StringComparison.OrdinalIgnoreCase)),
                "The missing closing brace was reported in Model.cs at line two");

            nextError.Invoke();
            var caret = Find(window, "CSharpCaretPosition");
            WaitFor(() => caret.Name.StartsWith("Ln 2, Col ", StringComparison.Ordinal),
                "Error navigation moved the caret to line two");
            Assert.Equal(malformed, EditorLines(input.Value.Value));

            input.SetValue(source.Replace("ticket_id", "delivery_id", StringComparison.Ordinal));
            WaitFor(() => !nextError.IsEnabled && saveSchema.IsEnabled && saveSample.IsEnabled &&
                schema.Value.Value.Contains("delivery_id", StringComparison.Ordinal) &&
                sample.Value.Value.Contains("delivery_id", StringComparison.Ordinal),
                "Corrected C# removed the diagnostic and regenerated fresh outputs");
            Assert.DoesNotContain("ticket_id", schema.Value.Value, StringComparison.Ordinal);
        });
    }

    /// <summary>Checks that the editor retains both drafts and resolves types across their source files.</summary>
    [DesktopFact]
    public void CSharpEditor_KeepsAndAnalyzesMultipleDrafts()
    {
        WithApp((window, _) =>
        {
            const string primaryModel = """
                namespace Tests;

                public class Ticket
                {
                    public required TicketDetails Details { get; init; }
                }
                """;
            const string relatedModel = """
                namespace Tests;

                public class TicketDetails
                {
                    public bool IsUrgent { get; init; }
                }
                """;

            Find(window, "CSharpToSchemaTab").AsTabItem().Select();
            var input = Find(window, "CSharpInput").Patterns.Value.Pattern;
            var files = Find(window, "CSharpFileList").AsComboBox();
            var nextError = Find(window, "NextCSharpErrorButton");
            var saveSchema = Find(window, "SaveSourceSchemaButton");
            var schema = Find(window, "SourceSchema").Patterns.Value.Pattern;

            input.SetValue(primaryModel);
            WaitFor(() => nextError.IsEnabled, "A reference to a missing draft reported a problem");

            Find(window, "NewCSharpFileButton").AsButton().Invoke();
            WaitFor(() => input.Value.Value.Length == 0, "The newly created C# draft opened empty");
            input.SetValue(relatedModel);
            WaitFor(() => !nextError.IsEnabled && saveSchema.IsEnabled &&
                schema.Value.Value.Contains("\"Details\"", StringComparison.Ordinal) &&
                schema.Value.Value.Contains("\"IsUrgent\"", StringComparison.Ordinal),
                "Adding the missing type resolved the reference across the two C# drafts");

            files.Select(0);
            files.Collapse();
            WaitFor(() => EditorLines(input.Value.Value) == primaryModel, "Switching back preserved the original draft");

            files.Select(1);
            files.Collapse();
            WaitFor(() => EditorLines(input.Value.Value) == relatedModel, "Returning to the second file preserved its draft");
        });
    }

    /// <summary>Checks statically inspected C# input, editable sample output, and generated C# export.</summary>
    [DesktopFact]
    public void CSharpWorkflows_ImportAndExport()
    {
        WithApp((window, directory) =>
        {
            var sourcePath = Path.Combine(directory, "Ticket.cs");
            File.WriteAllText(sourcePath, """
                using System.Text.Json.Serialization;
                namespace Tests;

                public class Ticket
                {
                    [JsonPropertyName("ticket_id")]
                    public int Id { get; set; }
                }
                """);

            Find(window, "CSharpToSchemaTab").AsTabItem().Select();
            ChooseFile(window, "AddCSharpFilesButton", sourcePath);
            var sourceSchema = Find(window, "SourceSchema").Patterns.Value.Pattern;
            var sample = Find(window, "SampleJson").Patterns.Value.Pattern;
            Assert.True(sourceSchema.IsReadOnly.Value);
            Assert.False(sample.IsReadOnly.Value);
            WaitFor(() => sourceSchema.Value.Value.Contains("ticket_id", StringComparison.Ordinal), "Schema from Ticket.cs");

            const string editedSample = """{"ticket_id": 7}""";
            sample.SetValue(editedSample);
            var samplePath = Path.Combine(directory, "sample.json");
            ChooseFile(window, "SaveSampleJsonButton", samplePath);
            Assert.Equal(editedSample, File.ReadAllText(samplePath));

            var schemaPath = Path.Combine(directory, "ticket.schema.json");
            File.WriteAllText(schemaPath, sourceSchema.Value.Value);
            Find(window, "SchemaToCSharpTab").AsTabItem().Select();
            ChooseFile(window, "OpenSchemaButton", schemaPath);
            var model = Find(window, "GeneratedCSharp").Patterns.Value.Pattern;
            Assert.True(model.IsReadOnly.Value);
            WaitFor(() => model.Value.Value.Contains("class Ticket", StringComparison.Ordinal), "Generated Ticket class");

            var classPath = Path.Combine(directory, "GeneratedTicket.cs");
            ChooseFile(window, "SaveCSharpButton", classPath);
            Assert.Contains("class Ticket", File.ReadAllText(classPath), StringComparison.Ordinal);
        });
    }

    /// <summary>Runs a workflow in a new process and a temporary file directory.</summary>
    private static void WithApp(Action<Window, string> check)
    {
        using var automation = new UIA3Automation();
        using var app = Application.Launch(DesktopFactAttribute.ExecutablePath!);
        var directory = Directory.CreateTempSubdirectory("BriareusUi-");
        try
        {
            var window = Retry.WhileNull(() =>
            {
                var candidate = app.GetMainWindow(automation, TimeSpan.FromMilliseconds(250));
                return candidate?.Properties.AutomationId.ValueOrDefault == "BriareusShell" ? candidate : null;
            }, TimeSpan.FromSeconds(35), throwOnTimeout: true, ignoreException: true,
                timeoutMessage: "Briareus did not open its tool window.").Result;
            Assert.NotNull(window);
            check(window, directory.FullName);
        }
        finally
        {
            app.Close();
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Finds a visible native control by its stable UI Automation identifier.</summary>
    private static AutomationElement Find(AutomationElement window, string automationId)
    {
        var element = Retry.WhileNull(() => window.FindFirstDescendant(condition => condition.ByAutomationId(automationId)),
            TimeSpan.FromSeconds(10), throwOnTimeout: true, timeoutMessage: $"Missing UI element {automationId}.").Result;
        Assert.NotNull(element);
        return element;
    }

    /// <summary>Uses the native file dialog to choose a unique test path.</summary>
    private static void ChooseFile(Window window, string buttonId, string path)
    {
        var button = Find(window, buttonId).AsButton();
        WaitFor(() => button.IsEnabled, $"{buttonId} enabled");
        button.Invoke();

        var desktop = window.Automation.GetDesktop();
        var processId = window.Properties.ProcessId.Value;
        AutomationElement? FindDialog() => desktop.FindFirstChild(condition =>
            condition.ByProcessId(processId).And(condition.ByClassName("#32770")));

        var modal = Retry.WhileNull(FindDialog, DialogTimeout, throwOnTimeout: true, ignoreException: true,
            timeoutMessage: $"Missing file dialog for {buttonId}.").Result;
        Assert.NotNull(modal);
        var fileName = Retry.WhileNull(() =>
        {
            var host = modal.FindFirstDescendant(condition => condition.ByAutomationId("FileNameControlHost"));
            return host?.FindFirstDescendant(condition => condition.ByControlType(ControlType.Edit))
                ?? modal.FindFirstDescendant(condition => condition.ByAutomationId("1148").And(condition.ByControlType(ControlType.Edit)));
        }, DialogTimeout, throwOnTimeout: true, ignoreException: true,
            timeoutMessage: $"Missing file name field for {buttonId}.").Result;
        Assert.NotNull(fileName);
        fileName.Patterns.Value.Pattern.SetValue(path);
        Find(modal, "1").AsButton().Invoke();
        WaitFor(() => FindDialog() is null, $"{buttonId} dialog closed");
        WaitFor(() => File.Exists(path), $"File exists for {buttonId}");
    }

    /// <summary>Waits for the visible workflow state with a diagnostic on timeout.</summary>
    private static void WaitFor(Func<bool> condition, string expectation) =>
        Retry.WhileFalse(condition, TimeSpan.FromSeconds(10), throwOnTimeout: true, timeoutMessage: expectation);

    /// <summary>Normalizes line endings so editor assertions focus on indentation and structure.</summary>
    private static string EditorLines(string text) => text.ReplaceLineEndings("\n").TrimEnd('\n');
}

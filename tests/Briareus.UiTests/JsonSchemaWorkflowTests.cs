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
            var schemaText = output.Value.Value;
            Assert.NotNull(Record.Exception(() => output.SetValue("{}")));
            Assert.Equal(schemaText, output.Value.Value);

            var jsonPath = Path.Combine(directory, "ticket.json");
            ChooseFile(window, "SaveInputJsonButton", jsonPath);
            Assert.Equal(sample, File.ReadAllText(jsonPath));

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
            var desktop = automation.GetDesktop();
            var window = Retry.WhileNull(() => desktop.FindFirstChild(condition => condition.ByProcessId(app.ProcessId)
                .And(condition.ByAutomationId("BriareusShell")))?.AsWindow(),
                TimeSpan.FromSeconds(12), throwOnTimeout: true, timeoutMessage: "Briareus did not open its tool window.").Result;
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
}

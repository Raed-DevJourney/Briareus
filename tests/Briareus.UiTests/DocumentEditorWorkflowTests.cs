using FlaUI.Core.AutomationElements;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Checks the bundled YAML and XML editors through Windows UI Automation.</summary>
[Collection("Briareus desktop")]
public sealed class DocumentEditorWorkflowTests
{
    /// <summary>Reports a duplicate key and returns to that line, then recognizes the corrected YAML stream.</summary>
    [DesktopFact]
    public void YamlEditor_ShowsAndNavigatesValidationIssues()
    {
        WithApp((window, _) =>
        {
            SelectTool(window, "YAML Editor");
            var sourceTab = Find(window, "YamlEditorSourceTab").AsTabItem();
            var validationTab = Find(window, "YamlEditorValidationTab").AsTabItem();
            Assert.Equal("YAML source", sourceTab.Name);
            Assert.Equal("Validation", validationTab.Name);
            Assert.True(sourceTab.IsSelected);

            const string invalid = "service:\n  port: 8000\n  port: 8080";
            Find(window, "YamlEditorSource").Patterns.Value.Pattern.SetValue(invalid);
            var status = Find(window, "YamlEditorValidationStatus");
            WaitFor(() => status.Name.Contains("1 error", StringComparison.OrdinalIgnoreCase),
                "The duplicate YAML key appeared in the live status.");

            validationTab.Select();
            Assert.True(validationTab.IsSelected);
            var diagnostic = Assert.Single(Find(window, "YamlEditorDiagnostics").AsListBox().Items);
            diagnostic.Select();
            Find(window, "YamlEditorGoToDiagnostic").AsButton().Invoke();
            WaitFor(() => sourceTab.IsSelected, "Go to source selected the YAML source tab.");
            WaitFor(() => Find(window, "YamlEditorCaret").Name.Contains("Line 3", StringComparison.OrdinalIgnoreCase),
                "The source caret moved to the duplicate key on line 3.");

            const string corrected = "# Briareus sample\nservice:\n  port: 8080\n---\nfeatures: [editor, validation]";
            var editor = Find(window, "YamlEditorSource").Patterns.Value.Pattern;
            editor.SetValue(corrected);
            WaitFor(() => status.Name.Contains("Valid YAML", StringComparison.OrdinalIgnoreCase) &&
                status.Name.Contains("2 documents", StringComparison.OrdinalIgnoreCase),
                "Live validation passed after the YAML was corrected.");
            Assert.Equal(corrected, editor.Value.Value);
        }, discardUnsavedChanges: true);
    }

    /// <summary>Infers read-only XSD, detects a schema mismatch and revalidates the edited XML.</summary>
    [DesktopFact]
    public void XmlSchema_InfersAndValidatesTheSharedSource()
    {
        WithApp((window, _) =>
        {
            SelectTool(window, "XML Schema");
            var source = Find(window, "XmlDocumentEditor").Patterns.Value.Pattern;
            const string malformed = "<order>\n  <quantity>3</order>";
            source.SetValue(malformed);
            var status = Find(window, "XmlStatus");
            WaitFor(() => status.Name.Contains("not well formed", StringComparison.OrdinalIgnoreCase),
                "The XML reader reported the mismatched closing element.");

            const string valid = "<order>\n  <quantity>3</quantity>\n</order>";
            source.SetValue(valid);
            var generated = Find(window, "XmlGeneratedSchemaEditor").Patterns.Value.Pattern;
            WaitFor(() => generated.Value.Value.Contains("name=\"quantity\"", StringComparison.Ordinal),
                "The generated XSD described the sample's child element.");
            Assert.True(generated.IsReadOnly.Value);

            Find(window, "XmlValidationTab").AsTabItem().Select();
            Assert.Equal(valid, source.Value.Value);
            Find(window, "XmlValidationSchemaEditor").Patterns.Value.Pattern.SetValue("""
                <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
                  <xs:element name="order">
                    <xs:complexType><xs:sequence>
                      <xs:element name="quantity" type="xs:int" />
                    </xs:sequence></xs:complexType>
                  </xs:element>
                </xs:schema>
                """);

            source.SetValue("<order>\n  <quantity>three</quantity>\n</order>");
            Find(window, "XmlValidateButton").AsButton().Invoke();
            WaitFor(() => status.Name.Contains("did not pass", StringComparison.OrdinalIgnoreCase),
                "XSD validation rejected a word where an integer was required.");
            Assert.NotEmpty(Find(window, "XmlDiagnosticList").AsListBox().Items);

            source.SetValue(valid);
            Find(window, "XmlValidateButton").AsButton().Invoke();
            WaitFor(() => status.Name.Contains("valid against", StringComparison.OrdinalIgnoreCase),
                "XSD validation accepted the corrected integer.");
        }, discardUnsavedChanges: true);
    }
}

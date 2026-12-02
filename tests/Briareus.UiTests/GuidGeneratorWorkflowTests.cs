using FlaUI.Core.AutomationElements;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Exercises GUID generation in the published desktop shell.</summary>
[Collection("Briareus desktop")]
public sealed class GuidGeneratorWorkflowTests
{
    /// <summary>Generates and reformats an entire batch without replacing its values.</summary>
    [DesktopFact]
    public void GuidGenerator_GeneratesAndReformatsTheCurrentBatch()
    {
        WithApp((window, _) =>
        {
            var tools = Find(window, "InstalledTools").AsListBox();
            Assert.Single(tools.Items, item => item.Name == "GUID Generator").Select();
            var output = Find(window, "GuidOutput").Patterns.Value.Pattern;
            Find(window, "GuidCount").Patterns.Value.Pattern.SetValue("3");
            Find(window, "GuidGenerate").AsButton().Invoke();
            WaitFor(() => output.Value.Value.Split('\n').Length == 3, "Three GUIDs appeared");
            var original = output.Value.Value.Split('\n').Select(line => Guid.Parse(line.Trim())).ToArray();
            Find(window, "GuidUppercase").AsCheckBox().IsChecked = true;
            WaitFor(() => output.Value.Value == output.Value.Value.ToUpperInvariant(), "The batch changed to uppercase");
            Assert.Equal(original, output.Value.Value.Split('\n').Select(line => Guid.Parse(line.Trim())).ToArray());
        });
    }
}

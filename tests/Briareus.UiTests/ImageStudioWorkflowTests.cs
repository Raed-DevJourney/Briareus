using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Exercises Image Studio's export, SVG reporting, busy lock, and unsaved-work prompt in the running application.</summary>
[Collection("Briareus desktop")]
public sealed class ImageStudioWorkflowTests
{
    private const string MessageBoxNoButtonId = "7";

    /// <summary>Writes the format named by the typed file extension, not the format of the selected dialog filter.</summary>
    [DesktopFact]
    public void Export_FollowsTheTypedFileExtension()
    {
        WithApp((window, directory) =>
        {
            SelectTool(window, "Image Studio");
            var path = Path.Combine(directory, "painting.jpg");

            ChooseFile(window, "ImageStudioExport", path);

            var status = Find(window, "ImageStudioStatus");
            WaitFor(() => status.Name.Contains("as JPEG at quality 90", StringComparison.Ordinal), "The status named the written format");
            Assert.Equal(new byte[] { 0xFF, 0xD8 }, File.ReadAllBytes(path)[..2]);
        });
    }

    /// <summary>Names an attribute the preview does not draw, and saves a draft that the preview rejects.</summary>
    [DesktopFact]
    public void Svg_NamesWhatItDoesNotDrawAndSavesAnUnpreviewableDraft()
    {
        const string partlyDrawn = """
            <svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"><rect width="16" height="16" stroke-miterlimit="2" /></svg>
            """;
        const string draft = """<svg xmlns="http://www.w3.org/2000/svg"><use href="#later" /></svg>""";

        WithApp((window, directory) =>
        {
            SelectTool(window, "Image Studio");
            Find(window, "ImageStudioSvgTab").AsTabItem().Select();
            var source = Find(window, "ImageStudioSvgCode").Patterns.Value.Pattern;
            var status = Find(window, "ImageStudioStatus");

            source.SetValue(partlyDrawn);
            Find(window, "ImageStudioPreviewSvg").AsButton().Invoke();
            WaitFor(() => status.Name.Contains("Not drawn: stroke-miterlimit", StringComparison.Ordinal),
                "The status named the attribute that is not drawn");

            source.SetValue(draft);
            var path = Path.Combine(directory, "draft.svg");
            ChooseFile(window, "ImageStudioSaveSvg", path);

            Assert.Equal(draft, File.ReadAllText(path));
            WaitFor(() => status.Name.Contains("Saved draft.svg. The preview cannot draw it yet", StringComparison.Ordinal),
                "The status confirmed the save and explained the preview");
        }, discardUnsavedChanges: true);
    }

    /// <summary>Keeps every paint command disabled while a filter runs in the background.</summary>
    [DesktopFact]
    public void Paint_LocksItsCommandsWhileAFilterRuns()
    {
        WithApp((window, _) =>
        {
            SelectTool(window, "Image Studio");
            Find(window, "ImageStudioPaintTab").AsTabItem().Select();
            SetText(window, "Canvas width", "2048");
            SetText(window, "Canvas height", "2048");
            Find(window, "ImageStudioNewCanvas").AsButton().Invoke();
            var status = Find(window, "ImageStudioStatus");
            WaitFor(() => status.Name.Contains("2,048 × 2,048", StringComparison.Ordinal), "The large canvas was created");

            var filters = FindByName(window, "Layer filter").AsComboBox();
            filters.Select(4);
            filters.Collapse();
            var addLayer = Find(window, "ImageStudioAddLayer");
            var newCanvas = Find(window, "ImageStudioNewCanvas");
            Find(window, "ImageStudioApplyFilter").AsButton().Invoke();

            var locked = Retry.WhileTrue(() => addLayer.IsEnabled || newCanvas.IsEnabled, TimeSpan.FromSeconds(10),
                TimeSpan.FromMilliseconds(10), throwOnTimeout: false, ignoreException: true).Success;
            Assert.True(locked, "The paint commands were disabled while the filter ran.");
            WaitFor(() => status.Name.Contains("Filter applied", StringComparison.Ordinal), "The filter finished");
            WaitFor(() => addLayer.IsEnabled && newCanvas.IsEnabled, "The paint commands were enabled again");
        }, discardUnsavedChanges: true);
    }

    /// <summary>Asks before closing with unsaved SVG source and keeps the application open when the answer is no.</summary>
    [DesktopFact]
    public void Close_AsksBeforeDiscardingUnsavedSvgSource()
    {
        const string edited = """<svg xmlns="http://www.w3.org/2000/svg" width="8" height="8"><rect width="8" height="8" /></svg>""";

        WithApp((window, _) =>
        {
            SelectTool(window, "Image Studio");
            Find(window, "ImageStudioSvgTab").AsTabItem().Select();
            var source = Find(window, "ImageStudioSvgCode").Patterns.Value.Pattern;
            source.SetValue(edited);

            var closing = Task.Run(window.Close);
            var prompt = WaitForDialog(window, "unsaved Image Studio work");
            var question = prompt.FindFirstDescendant(condition => condition.ByControlType(ControlType.Text));
            Assert.NotNull(question);
            Assert.Contains("SVG source that has not been saved", question.Name, StringComparison.Ordinal);

            Find(prompt, MessageBoxNoButtonId).AsButton().Invoke();
            WaitFor(() => FindDialog(window) is null, "The prompt closed");
            Assert.True(closing.Wait(TimeSpan.FromSeconds(10)), "The close request returned.");
            Assert.Equal(edited, Find(window, "ImageStudioSvgCode").Patterns.Value.Pattern.Value.Value);
        }, discardUnsavedChanges: true);
    }

    /// <summary>Finds a control by the accessible name that assistive technology announces.</summary>
    private static AutomationElement FindByName(Window window, string name)
    {
        var element = Retry.WhileNull(() => window.FindFirstDescendant(condition => condition.ByName(name)),
            TimeSpan.FromSeconds(10), throwOnTimeout: true, ignoreException: true, timeoutMessage: $"Missing UI element named {name}.").Result;
        Assert.NotNull(element);
        return element;
    }

    /// <summary>Replaces the text of a field identified by its accessible name.</summary>
    private static void SetText(Window window, string name, string text) =>
        FindByName(window, name).Patterns.Value.Pattern.SetValue(text);
}

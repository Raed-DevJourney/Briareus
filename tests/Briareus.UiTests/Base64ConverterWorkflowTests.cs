using System.Text;
using FlaUI.Core.AutomationElements;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Exercises the published Base64 Converter using its native Windows controls.</summary>
[Collection("Briareus desktop")]
public sealed class Base64ConverterWorkflowTests
{
    private const string SamplePng = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAYCAIAAAAUMWhjAAAANklEQVR4nGMQEJUhCTXfOEESYhi1YNSCUQtGLSDCgh93NpGEMsuXk4RGLRi1YNSCUQvKCVsAAKr11P3pXTHLAAAAAElFTkSuQmCC";

    /// <summary>Checks UTF-8 text conversion in both directions and disables stale exports after editing.</summary>
    [DesktopFact]
    public void Base64Converter_RoundTripsTextAndInvalidatesEditedResults()
    {
        const string original = "Café ☕ · مرحبا";
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(original));

        WithConverter(window =>
        {
            var input = Find(window, "Base64Input").Patterns.Value.Pattern;
            var output = Find(window, "Base64Output").Patterns.Value.Pattern;
            Assert.True(output.IsReadOnly.Value);
            input.SetValue(original);
            Find(window, "Base64ConvertButton").AsButton().Invoke();
            WaitFor(() => output.Value.Value == encoded, "Text is encoded as UTF-8 Base64");
            Assert.True(Find(window, "Base64CopyButton").IsEnabled);
            Assert.True(Find(window, "Base64SaveButton").IsEnabled);

            Find(window, "Base64ToTextTab").AsTabItem().Select();
            input = Find(window, "Base64Input").Patterns.Value.Pattern;
            output = Find(window, "Base64Output").Patterns.Value.Pattern;
            input.SetValue(encoded);
            Find(window, "Base64ConvertButton").AsButton().Invoke();
            WaitFor(() => output.Value.Value == original, "Base64 is decoded back to the original text");

            input.SetValue("invalid?");
            var copy = Find(window, "Base64CopyButton");
            WaitFor(() => !copy.IsEnabled, "Editing the input disabled copying the old result");
            Find(window, "Base64ConvertButton").AsButton().Invoke();
            WaitFor(() => Find(window, "Base64Status").Name.Contains("Base64", StringComparison.OrdinalIgnoreCase),
                "Invalid Base64 is reported in the accessible status");
            Assert.False(Find(window, "Base64SaveButton").IsEnabled);
        });
    }

    /// <summary>Checks that a pasted image data URL generates a visible preview and can be exported.</summary>
    [DesktopFact]
    public void Base64Converter_PreviewsImageDataUrl()
    {
        WithConverter(window =>
        {
            Find(window, "Base64ToImageTab").AsTabItem().Select();
            Find(window, "Base64Input").Patterns.Value.Pattern.SetValue("data:image/png;base64," + SamplePng);
            Find(window, "Base64ConvertButton").AsButton().Invoke();
            var save = Find(window, "Base64SaveButton");
            WaitFor(() => save.IsEnabled, "The decoded PNG is available to save");
            Assert.False(Find(window, "Base64ImagePreview").IsOffscreen);
            Assert.True(Find(window, "Base64CopyButton").IsEnabled);
        });
    }

    /// <summary>Opens the packaged tool by name, independent of its position in the sidebar.</summary>
    private static void WithConverter(Action<Window> check) => WithApp((window, _) =>
    {
        var tools = Find(window, "InstalledTools").AsListBox();
        Assert.Single(tools.Items, tool => tool.Name == "Base64 Converter").Select();
        check(window);
    });
}

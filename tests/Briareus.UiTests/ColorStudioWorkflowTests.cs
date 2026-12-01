using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Exercises the published Color Studio through its native Windows controls.</summary>
[Collection("Briareus desktop")]
public sealed class ColorStudioWorkflowTests
{
    /// <summary>Verifies live conversion, invalid input recovery, and accessible picker values.</summary>
    [DesktopFact]
    public void ColorStudio_ConvertsCodesAndRecoversFromInvalidInput()
    {
        WithColorStudio(window =>
        {
            var input = Find(window, "ColorStudioInput").Patterns.Value.Pattern;
            var hex = Find(window, "ColorStudioHex").Patterns.Value.Pattern;
            var rgb = Find(window, "ColorStudioRgb").Patterns.Value.Pattern;
            var picker = Find(window, "ColorStudioPicker").Patterns.Value.Pattern;
            var status = Find(window, "ColorStudioStatus");
            Assert.False(input.IsReadOnly.Value);
            Assert.True(hex.IsReadOnly.Value);

            input.SetValue("#369");
            WaitFor(() => hex.Value.Value == "#336699" && picker.Value.Value == "#336699",
                "Short HEX converted and the graphical picker updated");
            Assert.Matches(@"^rgb\(51(?:,\s*|\s+)102(?:,\s*|\s+)153\)$", rgb.Value.Value);
            Assert.StartsWith("oklch(", Find(window, "ColorStudioOklch").Patterns.Value.Pattern.Value.Value);

            input.SetValue("not a color");
            WaitFor(() => status.Name.Contains("Enter a valid active color", StringComparison.Ordinal),
                "Invalid color input was reported");
            Assert.Equal("#336699", hex.Value.Value);

            input.SetValue("hsl(120 100% 25%)");
            WaitFor(() => hex.Value.Value == "#008000", "Valid HSL restored the current color");
            Assert.True(Find(window, "ColorStudioCopyHex").IsEnabled);

            picker.SetValue("rgba(255, 0, 0, 1)");
            WaitFor(() => hex.Value.Value == "#FF0000", "Changing the accessible picker updated the conversions");

            var hue = Find(window, "ColorStudioHue").Patterns.RangeValue.Pattern;
            hue.SetValue(hue.Maximum.Value);
            WaitFor(() => hue.Value.Value == 359 && hex.Value.Value == "#FF0004",
                "The hue slider stayed at its upper endpoint and showed the matching color");

            input.SetValue("#808080");
            hue.SetValue(210);
            WaitFor(() => hue.Value.Value == 210 && hex.Value.Value == "#808080", "Gray retained a hue for later edits");
            Find(window, "ColorStudioSaturation").Patterns.RangeValue.Pattern.SetValue(100);
            WaitFor(() => hex.Value.Value == "#004080", "Increasing saturation used the hue chosen for gray");
        });
    }

    /// <summary>Verifies palette shuffling, swatch selection, and a direction-aware gradient.</summary>
    [DesktopFact]
    public void ColorStudio_ExploresPalettesAndChecksContrast()
    {
        WithColorStudio(window =>
        {
            Find(window, "ColorStudioExplore").AsTabItem().Select();
            var palette = Find(window, "ColorStudioPaletteSwatches");
            var original = ReadSwatches(palette).Select(swatch => swatch.Name).ToArray();
            Assert.Equal(4, original.Length);
            Find(window, "ColorStudioShuffle").AsButton().Invoke();
            WaitFor(() =>
            {
                var colors = ReadSwatches(palette);
                return colors.Length == 4 && !original.SequenceEqual(colors.Select(swatch => swatch.Name));
            }, "Shuffling replaced the visible palette swatches");

            var swatches = ReadSwatches(palette);
            var color = swatches[0].Name;
            Assert.Matches(@"^Use #[0-9A-F]{6}$", color);
            swatches[0].AsButton().Invoke();
            var hex = Find(window, "ColorStudioHex").Patterns.Value.Pattern;
            WaitFor(() => hex.Value.Value == color["Use ".Length..], "The chosen swatch became the current color");

            Find(window, "ColorStudioInput").Patterns.Value.Pattern.SetValue("#000");
            Find(window, "ColorStudioGradientContrast").AsTabItem().Select();
            Find(window, "ColorStudioSecondaryInput").Patterns.Value.Pattern.SetValue("#FFF");
            Find(window, "ColorStudioGradientAngle").Patterns.RangeValue.Pattern.SetValue(45);
            var gradient = Find(window, "ColorStudioGradientCss").Patterns.Value.Pattern;
            WaitFor(() => gradient.Value.Value.Contains("45deg", StringComparison.Ordinal) &&
                gradient.Value.Value.Contains("#000000", StringComparison.Ordinal) &&
                gradient.Value.Value.Contains("#FFFFFF", StringComparison.Ordinal), "The gradient retained both stops and its angle");
            Assert.Matches(@"^21(?:[.,]0+)?\s*:\s*1$", Find(window, "ColorStudioContrastRatio").Name);
            Assert.Contains("AAA pass", Find(window, "ColorStudioContrastNormal").Name, StringComparison.Ordinal);
        });
    }

    /// <summary>Finds the color buttons currently rendered for a palette.</summary>
    private static AutomationElement[] ReadSwatches(AutomationElement palette) =>
        palette.FindAllDescendants(condition => condition.ByControlType(ControlType.Button));

    /// <summary>Opens the newly packaged tool without depending on its position in the sidebar.</summary>
    private static void WithColorStudio(Action<Window> check) => WithApp((window, _) =>
    {
        var tools = Find(window, "InstalledTools").AsListBox();
        Assert.Single(tools.Items, tool => tool.Name == "Color Studio").Select();
        check(window);
    });
}

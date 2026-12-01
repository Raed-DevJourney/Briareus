using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace Briareus.Tools.ColorStudio;

/// <summary>Coordinates the color picker, palettes, and comparison tools for one workspace.</summary>
public partial class ColorStudioView : UserControl
{
    private static readonly SrgbColor DefaultColor = new(131, 216, 200);
    private static readonly SrgbColor DefaultComparison = new(16, 21, 28);
    private static readonly SrgbColor Black = new(0, 0, 0);
    private static readonly SrgbColor White = new(255, 255, 255);
    private const string ColorInputHelp = "Use an opaque color such as #83D8C8, rgb(131 216 200), or hsl(169 52% 68%).";

    private SrgbColor activeColor;
    private SrgbColor comparisonColor;
    private IReadOnlyList<SrgbColor> harmonyColors = [];
    private bool activeInputIsValid = true;
    private bool comparisonInputIsValid = true;
    private bool synchronizing;
    private bool viewReady;

    /// <summary>Initializes the tool with an editable color, comparison color, and palette.</summary>
    public ColorStudioView()
    {
        InitializeComponent();
        Picker.HsvChanged += OnPickerHsvChanged;
        HarmonyKind.ItemsSource = new Option<ColorHarmony>[]
        {
            new("Complementary", ColorHarmony.Complementary),
            new("Analogous", ColorHarmony.Analogous),
            new("Triadic", ColorHarmony.Triadic),
            new("Tetradic", ColorHarmony.Tetradic),
            new("Split complementary", ColorHarmony.SplitComplementary),
            new("Monochromatic", ColorHarmony.Monochromatic)
        };
        HarmonyKind.SelectedIndex = 0;
        VariationKind.ItemsSource = Enum.GetValues<ColorVariation>();
        VariationKind.SelectedItem = ColorVariation.Tints;
        PaletteCategory.ItemsSource = new Option<PaletteTheme>[]
        {
            new("All themes", PaletteTheme.All),
            new("Warm", PaletteTheme.Warm),
            new("Cool", PaletteTheme.Cool),
            new("Pastel", PaletteTheme.Pastel),
            new("Earthy", PaletteTheme.Earthy),
            new("Vibrant", PaletteTheme.Vibrant)
        };
        PaletteCategory.SelectedIndex = 0;
        comparisonColor = DefaultComparison;
        SecondaryInput.Text = comparisonColor.ToHex();
        viewReady = true;
        SetActiveColor(DefaultColor);
        LoadPalettes();
    }

    /// <summary>Applies a valid typed color without interrupting editing or changing the input spelling.</summary>
    private void OnColorInputChanged(object sender, TextChangedEventArgs args)
    {
        if (!viewReady || synchronizing)
        {
            return;
        }

        activeInputIsValid = SrgbColor.TryParse(ColorInput.Text, out var color);
        UpdateInputBorder(ColorInput, activeInputIsValid);
        if (activeInputIsValid)
        {
            SetActiveColor(color, updateInput: false);
        }
        else
        {
            ReportStatus();
        }
    }

    /// <summary>Updates the comparison using the last valid secondary input.</summary>
    private void OnSecondaryInputChanged(object sender, TextChangedEventArgs args)
    {
        if (!viewReady || synchronizing)
        {
            return;
        }

        comparisonInputIsValid = SrgbColor.TryParse(SecondaryInput.Text, out var color);
        UpdateInputBorder(SecondaryInput, comparisonInputIsValid);
        if (comparisonInputIsValid)
        {
            comparisonColor = color;
            UpdateComparison();
        }

        ReportStatus();
    }

    /// <summary>Applies the picker color and its exact coordinates, including achromatic adjustments.</summary>
    private void OnPickerHsvChanged(object? sender, EventArgs args)
    {
        if (viewReady && !synchronizing)
        {
            SetActiveColor(Picker.SelectedColor, channels: Picker.Hsv);
        }
    }

    /// <summary>Applies a precise slider change and preserves the chosen hue for neutral colors.</summary>
    private void OnChannelChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (viewReady && !synchronizing)
        {
            var channels = Picker.Hsv;
            if (sender == HueSlider)
            {
                channels.Hue = args.NewValue;
            }
            else if (sender == SaturationSlider)
            {
                channels.Saturation = args.NewValue / 100;
            }
            else
            {
                channels.Value = args.NewValue / 100;
            }

            SetActiveColor(SrgbColor.FromHsv(channels.Hue, channels.Saturation, channels.Value), channels: channels);
        }
    }

    /// <summary>Synchronizes the active color without cycling programmatic picker and slider events.</summary>
    private void SetActiveColor(
        SrgbColor color,
        bool updateInput = true,
        (double Hue, double Saturation, double Value)? channels = null)
    {
        var refresh = color != activeColor || HexValue.Text.Length == 0;
        activeColor = color;

        synchronizing = true;
        try
        {
            if (channels is { } coordinates)
            {
                Picker.SetHsv(coordinates.Hue, coordinates.Saturation, coordinates.Value);
            }
            else
            {
                Picker.SelectedColor = color;
            }

            var (hue, saturation, value) = Picker.Hsv;
            HueSlider.Value = hue;
            SaturationSlider.Value = saturation * 100;
            BrightnessSlider.Value = value * 100;
            HueValue.Text = FormattableString.Invariant($"{HueSlider.Value:0}°");
            SaturationValue.Text = FormattableString.Invariant($"{saturation * 100:0}%");
            BrightnessValue.Text = FormattableString.Invariant($"{value * 100:0}%");
            if (updateInput)
            {
                activeInputIsValid = true;
                ColorInput.Text = color.ToHex();
                UpdateInputBorder(ColorInput, isValid: true);
            }
        }
        finally
        {
            synchronizing = false;
        }

        if (refresh)
        {
            UpdateColorValues();
            UpdateHarmony();
            UpdateVariations();
            UpdateComparison();
        }

        ReportStatus();
    }

    /// <summary>Updates the active swatch and its copy-ready representations.</summary>
    private void UpdateColorValues()
    {
        ActiveSwatch.Background = CreateBrush(activeColor);
        SwatchHex.Text = HexValue.Text = activeColor.ToHex();
        SwatchHex.Foreground = ChooseSwatchText(activeColor);
        RgbValue.Text = activeColor.ToCssRgb();
        HslValue.Text = activeColor.ToCssHsl();
        OklchValue.Text = activeColor.ToCssOklch();
        CmykValue.Text = activeColor.ToCmyk();
    }

    /// <summary>Regenerates the harmony after the relationship changes.</summary>
    private void OnHarmonyChanged(object sender, SelectionChangedEventArgs args)
    {
        if (viewReady)
        {
            UpdateHarmony();
        }
    }

    /// <summary>Displays the current color relationship as a selectable row of swatches.</summary>
    private void UpdateHarmony()
    {
        var kind = HarmonyKind.SelectedValue is ColorHarmony selected ? selected : ColorHarmony.Complementary;
        harmonyColors = ColorAnalysis.CreateHarmony(activeColor, kind);
        HarmonySwatches.ItemsSource = MakeSwatches(harmonyColors);
    }

    /// <summary>Regenerates tonal variations after the variation type changes.</summary>
    private void OnVariationChanged(object sender, SelectionChangedEventArgs args)
    {
        if (viewReady)
        {
            UpdateVariations();
        }
    }

    /// <summary>Displays tints, shades, or tones of the active color.</summary>
    private void UpdateVariations()
    {
        var kind = VariationKind.SelectedItem is ColorVariation selected ? selected : ColorVariation.Tints;
        VariationSwatches.ItemsSource = MakeSwatches(ColorAnalysis.CreateVariations(activeColor, kind));
    }

    /// <summary>Filters the local palette library when the category changes.</summary>
    private void OnPaletteCategoryChanged(object sender, SelectionChangedEventArgs args)
    {
        if (viewReady)
        {
            LoadPalettes();
        }
    }

    /// <summary>Loads the current theme and selects its first available palette.</summary>
    private void LoadPalettes()
    {
        var theme = GetPaletteTheme();
        PaletteChoice.ItemsSource = theme == PaletteTheme.All
            ? ColorPalettes.All
            : ColorPalettes.All.Where(palette => palette.Theme == theme).ToArray();
        PaletteChoice.SelectedIndex = 0;
    }

    /// <summary>Displays the colors belonging to the selected palette.</summary>
    private void OnPaletteChanged(object sender, SelectionChangedEventArgs args)
    {
        if (viewReady)
        {
            PaletteSwatches.ItemsSource = (PaletteChoice.SelectedItem is ColorPalette palette)
                ? MakeSwatches(palette.Colors)
                : Array.Empty<Swatch>();
        }
    }

    /// <summary>Selects a different palette within the current theme when possible.</summary>
    private void OnShuffleClicked(object sender, RoutedEventArgs args)
    {
        PaletteChoice.SelectedItem = ColorPalettes.PickRandom(PaletteChoice.SelectedItem as ColorPalette, GetPaletteTheme());
    }

    /// <summary>Gets the category for the palette list and shuffle command.</summary>
    private PaletteTheme GetPaletteTheme() => PaletteCategory.SelectedValue is PaletteTheme theme ? theme : PaletteTheme.All;

    /// <summary>Makes the selected swatch active and puts keyboard focus on the updated input.</summary>
    private void OnSwatchClicked(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: Swatch swatch })
        {
            SetActiveColor(swatch.Color);
            ColorInput.Focus();
        }
    }

    /// <summary>Swaps the two colors used for contrast and for the gradient.</summary>
    private void OnSwapClicked(object sender, RoutedEventArgs args)
    {
        var nextColor = comparisonColor;
        comparisonColor = activeColor;
        comparisonInputIsValid = true;
        SecondaryInput.Text = comparisonColor.ToHex();
        UpdateInputBorder(SecondaryInput, isValid: true);
        SetActiveColor(nextColor);
    }

    /// <summary>Refreshes the comparison previews and evaluates the WCAG text thresholds.</summary>
    private void UpdateComparison()
    {
        ComparisonForeground.Background = ContrastSampleText.Foreground = CreateBrush(activeColor);
        ComparisonForegroundHex.Foreground = ChooseSwatchText(activeColor);
        ComparisonForegroundHex.Text = activeColor.ToHex();
        ContrastSample.Background = CreateBrush(comparisonColor);
        var ratio = ColorAnalysis.ContrastRatio(activeColor, comparisonColor);
        var displayedRatio = Math.Truncate(ratio * 100) / 100;
        ContrastRatio.Text = FormattableString.Invariant($"{displayedRatio:F2}:1");
        NormalContrast.Text = $"Normal text: AA {ResultFor(ratio, 4.5)} · AAA {ResultFor(ratio, 7)}";
        LargeContrast.Text = $"Large text: AA {ResultFor(ratio, 3)} · AAA {ResultFor(ratio, 4.5)}";
        UpdateGradient();
    }

    /// <summary>Evaluates a contrast threshold using the original, unrounded ratio.</summary>
    private static string ResultFor(double ratio, double threshold) => ratio >= threshold ? "pass" : "fail";

    /// <summary>Updates both the CSS value and its visual gradient after the angle changes.</summary>
    private void OnAngleChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (viewReady)
        {
            UpdateGradient();
        }
    }

    /// <summary>Recalculates the CSS gradient direction for the resized preview rectangle.</summary>
    private void OnGradientPreviewResized(object sender, SizeChangedEventArgs args)
    {
        if (viewReady)
        {
            DrawGradient();
        }
    }

    /// <summary>Updates the angle readout and the generated CSS.</summary>
    private void UpdateGradient()
    {
        AngleValue.Text = FormattableString.Invariant($"{GradientAngle.Value:0}°");
        GradientCss.Text = ColorAnalysis.ToCssGradient(activeColor, comparisonColor, GradientAngle.Value);
        DrawGradient();
    }

    /// <summary>Maps the CSS north-origin clockwise angle to stops through the preview's box.</summary>
    private void DrawGradient()
    {
        var border = GradientPreview.BorderThickness;
        var width = Math.Max(1, GradientPreview.ActualWidth - border.Left - border.Right);
        var height = Math.Max(1, GradientPreview.ActualHeight - border.Top - border.Bottom);
        var radians = GradientAngle.Value * Math.PI / 180;
        var x = Math.Sin(radians);
        var y = -Math.Cos(radians);
        var distance = (Math.Abs(x) * width + Math.Abs(y) * height) / 2;
        var offsetX = x * distance;
        var offsetY = y * distance;
        var gradient = new LinearGradientBrush(
            ToMediaColor(activeColor), ToMediaColor(comparisonColor),
            new Point(width / 2 - offsetX, height / 2 - offsetY),
            new Point(width / 2 + offsetX, height / 2 + offsetY))
        {
            MappingMode = BrushMappingMode.Absolute,
            ColorInterpolationMode = ColorInterpolationMode.SRgbLinearInterpolation
        };
        gradient.Freeze();
        GradientPreview.Background = gradient;
    }

    /// <summary>Copies the code associated with a conversion or gradient button.</summary>
    private void OnCopyValueClicked(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string value })
        {
            CopyText(value, "Copied to the clipboard.");
        }
    }

    /// <summary>Copies the current harmony as CSS custom properties.</summary>
    private void OnCopyHarmonyClicked(object sender, RoutedEventArgs args)
    {
        var css = new StringBuilder(":root {\n");
        for (var index = 0; index < harmonyColors.Count; index++)
        {
            css.Append(FormattableString.Invariant($"  --color-{index + 1}: {harmonyColors[index].ToHex()};\n"));
        }

        css.Append('}');
        CopyText(css.ToString(), "Copied harmony CSS.");
    }

    /// <summary>Copies the current palette as CSS custom properties.</summary>
    private void OnCopyPaletteClicked(object sender, RoutedEventArgs args)
    {
        if (PaletteChoice.SelectedItem is ColorPalette palette)
        {
            CopyText(palette.ToCssVariables(), "Copied palette CSS.");
        }
    }

    /// <summary>Copies text to Windows and reports clipboard contention without crashing.</summary>
    private void CopyText(string value, string successMessage)
    {
        try
        {
            Clipboard.SetText(value);
            ReportStatus(successMessage);
        }
        catch (ExternalException)
        {
            ReportStatus("The clipboard is busy. Try copying again.", isError: true);
        }
    }

    /// <summary>Updates input chrome while leaving shared system contrast resources active.</summary>
    private static void UpdateInputBorder(TextBox input, bool isValid) =>
        input.SetResourceReference(BorderBrushProperty, isValid ? "ControlBorderBrush" : "ErrorBrush");

    /// <summary>Reports validation and clipboard activity in the shared live status area.</summary>
    private void ReportStatus(string message = "Color values are ready to copy.", bool isError = false)
    {
        if (!activeInputIsValid || !comparisonInputIsValid)
        {
            var field = !activeInputIsValid ? "active color" : "background color";
            message = $"Enter a valid {field}. {ColorInputHelp} The last valid color is still in use.";
            isError = true;
        }

        StatusText.SetResourceReference(ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        if (StatusText.Text != message)
        {
            StatusText.Text = message;
            (StatusText.Parent as ScrollViewer)?.ScrollToTop();
            UIElementAutomationPeer.CreatePeerForElement(StatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>Creates the immutable color swatches shown by the three palette controls.</summary>
    private static Swatch[] MakeSwatches(IReadOnlyList<SrgbColor> colors) => colors.Select(color => new Swatch(color)).ToArray();

    /// <summary>Chooses the more legible of black and white for a color's hexadecimal label.</summary>
    private static Brush ChooseSwatchText(SrgbColor color) =>
        ColorAnalysis.ContrastRatio(color, Black) >= ColorAnalysis.ContrastRatio(color, White) ? Brushes.Black : Brushes.White;

    /// <summary>Creates a WPF brush for the given opaque sRGB color.</summary>
    private static Brush CreateBrush(SrgbColor color)
    {
        var brush = new SolidColorBrush(ToMediaColor(color));
        brush.Freeze();
        return brush;
    }

    /// <summary>Converts the domain color to a WPF color for display.</summary>
    private static Color ToMediaColor(SrgbColor color) => Color.FromRgb(color.Red, color.Green, color.Blue);

    /// <summary>Associates a UI label with a strongly typed option.</summary>
    /// <param name="Label">The text displayed in the option list.</param>
    /// <param name="Value">The corresponding domain value.</param>
    /// <typeparam name="T">The domain option type.</typeparam>
    private sealed record Option<T>(string Label, T Value);

    /// <summary>Provides the displayed and accessible values for a swatch button.</summary>
    private sealed class Swatch
    {
        /// <summary>Creates a selectable swatch from a color.</summary>
        internal Swatch(SrgbColor color)
        {
            Color = color;
            Hex = color.ToHex();
            Fill = CreateBrush(color);
        }

        /// <summary>Gets the color applied by the swatch.</summary>
        public SrgbColor Color { get; }

        /// <summary>Gets the hexadecimal color label.</summary>
        public string Hex { get; }

        /// <summary>Gets the swatch's color fill.</summary>
        public Brush Fill { get; }

        /// <summary>Gets the action described by the swatch's accessible name and tooltip.</summary>
        public string UseLabel => $"Use {Hex}";
    }
}

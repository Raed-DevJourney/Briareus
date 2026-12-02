using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Briareus.Tools.UnitConverter;

/// <summary>Connects the unit conversion controls to the local catalog and calculation engine.</summary>
public partial class UnitConverterView : UserControl
{
    private const NumberStyles InputNumberStyles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint |
        NumberStyles.AllowExponent;

    private bool updatingInputs;

    /// <summary>Initializes the workspace with an example value and the default measurement.</summary>
    public UnitConverterView()
    {
        InitializeComponent();
        Category.ItemsSource = UnitConversion.Categories;
        Category.SelectedIndex = 0;
        SourceValue.Text = "1";
    }

    /// <summary>Loads the two unit selectors when the measurement changes.</summary>
    private void OnCategoryChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Category.SelectedItem is not UnitCategory category)
        {
            return;
        }

        updatingInputs = true;
        FromUnit.ItemsSource = ToUnit.ItemsSource = category.Units;
        FromUnit.SelectedIndex = 0;
        ToUnit.SelectedIndex = 1;
        updatingInputs = false;
        UpdateResult();
    }

    /// <summary>Recalculates the result when the value or either unit changes.</summary>
    private void OnInputsChanged(object sender, RoutedEventArgs args) => UpdateResult();

    /// <summary>Reverses the conversion and uses the current result when it is available.</summary>
    private void OnSwap(object sender, RoutedEventArgs args)
    {
        updatingInputs = true;
        (FromUnit.SelectedItem, ToUnit.SelectedItem) = (ToUnit.SelectedItem, FromUnit.SelectedItem);
        if (CopyButton.IsEnabled)
        {
            SourceValue.Text = Result.Text;
        }

        updatingInputs = false;
        UpdateResult();
    }

    /// <summary>Copies the converted numeric value to the Windows clipboard.</summary>
    private void OnCopy(object sender, RoutedEventArgs args)
    {
        try
        {
            Clipboard.SetText(Result.Text);
            SetStatus("Copied the result to the clipboard.");
        }
        catch (ExternalException)
        {
            SetStatus("The Windows clipboard is busy. Try copying again.", isError: true);
        }
    }

    /// <summary>Validates entry text and displays the converted value without changing the user's input.</summary>
    private void UpdateResult()
    {
        if (updatingInputs || !IsInitialized || FromUnit.SelectedItem is not UnitDefinition from ||
            ToUnit.SelectedItem is not UnitDefinition to)
        {
            return;
        }

        var culture = CultureInfo.CurrentCulture;
        var input = SourceValue.Text.Trim();
        if (input.Length == 0)
        {
            ClearResult("Enter a value to convert.");
            return;
        }

        if (!decimal.TryParse(input, InputNumberStyles, culture, out var value))
        {
            var separator = culture.NumberFormat.NumberDecimalSeparator;
            ClearResult($"Enter a supported number using ‘{separator}’ as the decimal separator. Omit thousands separators.",
                isError: true);
            return;
        }

        if (value == 0 && HasNonZeroSignificand(input))
        {
            ClearResult("The entered value is too small to represent accurately.", isError: true);
            return;
        }

        if (!UnitConversion.TryConvert(value, from, to, out var converted, out var error))
        {
            ClearResult(error ?? "The value could not be converted.", isError: true);
            return;
        }

        Result.Text = UnitConversion.FormatResult(converted, culture);
        CopyButton.IsEnabled = true;
        SetStatus(string.Empty);
    }

    /// <summary>Checks whether an otherwise valid input would be rounded down to zero by decimal parsing.</summary>
    private static bool HasNonZeroSignificand(string input)
    {
        var exponentIndex = input.AsSpan().IndexOfAny('e', 'E');
        var significand = exponentIndex < 0 ? input.AsSpan() : input.AsSpan(0, exponentIndex);
        return significand.ContainsAnyInRange('1', '9');
    }

    /// <summary>Clears an outdated result and tells the user what input is needed.</summary>
    private void ClearResult(string message, bool isError = false)
    {
        Result.Clear();
        CopyButton.IsEnabled = false;
        SetStatus(message, isError);
    }

    /// <summary>Shows a status message and announces changes to assistive technology.</summary>
    private void SetStatus(string message, bool isError = false)
    {
        Status.SetResourceReference(TextBlock.ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        if (Status.Text != message)
        {
            Status.Text = message;
            UIElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}

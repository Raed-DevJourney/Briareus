using System.Windows;

namespace Briareus.Desktop;

/// <summary>Displays the application's help or diagnostics in a selectable, scrollable dialog.</summary>
public partial class InformationWindow : Window
{
    /// <summary>Sets the heading and read-only information displayed by the dialog.</summary>
    public InformationWindow(string heading, string information)
    {
        InitializeComponent();
        Title = heading;
        InformationText.Text = information;
    }
}

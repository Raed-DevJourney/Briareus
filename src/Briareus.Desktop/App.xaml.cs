using System.ComponentModel;
using System.Windows;

namespace Briareus.Desktop;

/// <summary>Starts the developer toolbox and keeps its shared colors in sync with Windows contrast settings.</summary>
public partial class App : Application
{
    /// <summary>Initializes theme resources before the desktop shell opens.</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        ThemeAccessibility.Apply(Resources);
        SystemParameters.StaticPropertyChanged += OnSystemSettingsChanged;
        base.OnStartup(e);
    }

    /// <summary>Disconnects the system theme listener when the application shuts down.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemSettingsChanged;
        base.OnExit(e);
    }

    /// <summary>Updates resource values on the application dispatcher after a high-contrast change.</summary>
    private void OnSystemSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
        {
            Dispatcher.InvokeAsync(() => ThemeAccessibility.Apply(Resources));
        }
    }
}

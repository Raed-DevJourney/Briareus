using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;

namespace Briareus.Desktop;

/// <summary>Starts the developer toolbox and keeps its shared colors in sync with Windows contrast settings.</summary>
public partial class App : Application
{
    private static readonly TimeSpan MinimumSplashTime = TimeSpan.FromMilliseconds(900);

    /// <summary>Shows a startup screen before tool discovery and hands the application lifetime to the shell.</summary>
    protected override async void OnStartup(StartupEventArgs e)
    {
        ThemeAccessibility.Apply(Resources);
        SystemParameters.StaticPropertyChanged += OnSystemSettingsChanged;
        base.OnStartup(e);

        var splash = new SplashWindow();
        splash.Show();

        try
        {
            // Let WPF render the splash before the shell discovers installed tools on the UI thread.
            await Dispatcher.Yield(DispatcherPriority.Background);
            var minimumDisplay = Task.Delay(MinimumSplashTime);
            var shell = new MainWindow();
            await minimumDisplay;

            MainWindow = shell;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            shell.Show();
        }
        finally
        {
            splash.Close();
        }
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

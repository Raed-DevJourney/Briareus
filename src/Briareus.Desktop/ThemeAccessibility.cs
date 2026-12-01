using System.Windows;
using System.Windows.Media;

namespace Briareus.Desktop;

/// <summary>Maps the shared theme roles to Windows colors while a high-contrast theme is active.</summary>
internal static class ThemeAccessibility
{
    /// <summary>Updates shared brushes and restores the desktop palette when high contrast is disabled.</summary>
    internal static void Apply(ResourceDictionary resources)
    {
        (string Key, Brush Brush)[] systemPalette =
        [
            ("AppBackgroundBrush", SystemColors.WindowBrush),
            ("PanelBackgroundBrush", SystemColors.WindowBrush),
            ("EditorBackgroundBrush", SystemColors.WindowBrush),
            ("SubtleBackgroundBrush", SystemColors.ControlBrush),
            ("HoverBrush", SystemColors.WindowBrush),
            ("BorderBrush", SystemColors.WindowTextBrush),
            ("ControlBorderBrush", SystemColors.WindowTextBrush),
            ("PrimaryTextBrush", SystemColors.WindowTextBrush),
            ("SecondaryTextBrush", SystemColors.WindowTextBrush),
            ("AccentBrush", SystemColors.HighlightBrush),
            ("AccentForegroundBrush", SystemColors.HighlightTextBrush),
            ("ErrorBrush", SystemColors.WindowTextBrush),
            ("WarningBrush", SystemColors.WindowTextBrush),
            ("FocusBrush", SystemColors.HotTrackBrush),
            ("SelectedBackgroundBrush", SystemColors.HighlightBrush),
            ("SelectedTextBrush", SystemColors.HighlightTextBrush),
        ];

        foreach (var (key, brush) in systemPalette)
        {
            if (SystemParameters.HighContrast)
            {
                resources[key] = brush;
            }
            else
            {
                resources.Remove(key);
            }
        }
    }
}

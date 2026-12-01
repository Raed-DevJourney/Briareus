using Xunit;

namespace Briareus.UiTests;

/// <summary>Marks tests that require an interactive Windows desktop and a locally built application.</summary>
internal sealed class DesktopFactAttribute : FactAttribute
{
    /// <summary>Reads the selected application executable for this test run.</summary>
    public static string? ExecutablePath => Environment.GetEnvironmentVariable("BRIAREUS_DESKTOP_EXE");

    /// <summary>Skips desktop interaction unless the caller supplies a local executable.</summary>
    public DesktopFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ExecutablePath))
        {
            Skip = "Set BRIAREUS_DESKTOP_EXE to run WPF automation on an interactive Windows desktop.";
        }
    }
}

using Xunit;

namespace Briareus.UiTests;

/// <summary>Marks tests that require an interactive Windows desktop and a locally built application.</summary>
/// <remarks>
/// The tests are skipped by default so that an ordinary test run does not need a desktop session. A run that is
/// expected to cover the UI sets BRIAREUS_REQUIRE_UI_TESTS, which turns a missing executable into a failure
/// instead of a silent skip.
/// </remarks>
internal sealed class DesktopFactAttribute : FactAttribute
{
    private const string ExecutableVariable = "BRIAREUS_DESKTOP_EXE";
    private const string RequiredVariable = "BRIAREUS_REQUIRE_UI_TESTS";

    /// <summary>Reads the selected application executable for this test run.</summary>
    public static string? ExecutablePath => Environment.GetEnvironmentVariable(ExecutableVariable);

    /// <summary>Gets whether this run must execute the desktop tests rather than skip them.</summary>
    public static bool IsRequired =>
        Environment.GetEnvironmentVariable(RequiredVariable) is { } value &&
        (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase));

    /// <summary>Skips desktop interaction unless the caller supplies a local executable or requires the tests.</summary>
    public DesktopFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ExecutablePath) && !IsRequired)
        {
            Skip = $"Set {ExecutableVariable} to run WPF automation on an interactive Windows desktop.";
        }
    }

    /// <summary>Returns the application executable, or explains what a required run is missing.</summary>
    /// <exception cref="InvalidOperationException">The tests are required but no executable is configured.</exception>
    public static string RequireExecutablePath() =>
        string.IsNullOrWhiteSpace(ExecutablePath)
            ? throw new InvalidOperationException(
                $"{RequiredVariable} is set, so the desktop tests must run. Set {ExecutableVariable} to the built Briareus.Desktop.exe.")
            : ExecutablePath;
}

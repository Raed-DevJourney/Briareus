using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.UIA3;
using Xunit;

namespace Briareus.UiTests;

/// <summary>Runs a desktop test against an isolated instance of the packaged application.</summary>
internal static class DesktopTestWindow
{
    private const string NativeDialogClassName = "#32770";
    private static readonly TimeSpan DialogTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Opens Briareus and closes the test instance after the workflow completes.</summary>
    /// <param name="check">The workflow to exercise using this instance and its scratch folder.</param>
    /// <param name="discardUnsavedChanges">Ends the isolated app process without opening its save confirmation.</param>
    internal static void WithApp(Action<Window, string> check, bool discardUnsavedChanges = false)
    {
        using var automation = new UIA3Automation();
        using var app = Application.Launch(DesktopFactAttribute.RequireExecutablePath());
        var directory = Directory.CreateTempSubdirectory("BriareusUi-");
        try
        {
            var window = Retry.WhileNull(() =>
            {
                var candidate = app.GetMainWindow(automation, TimeSpan.FromMilliseconds(250));
                return candidate?.Properties.AutomationId.ValueOrDefault == "BriareusShell" ? candidate : null;
            }, TimeSpan.FromSeconds(35), throwOnTimeout: true, ignoreException: true,
                timeoutMessage: "Briareus did not open its tool window.").Result;
            Assert.NotNull(window);
            check(window, directory.FullName);
        }
        finally
        {
            if (discardUnsavedChanges && !app.HasExited)
            {
                app.Kill();
            }
            else
            {
                app.Close();
            }

            directory.Delete(recursive: true);
        }
    }

    /// <summary>Finds a visible native control by its stable UI Automation identifier.</summary>
    /// <remarks>
    /// A lookup that UI Automation abandons because the application was briefly busy is tried again until the
    /// time limit, in the same way as a control that has not appeared yet.
    /// </remarks>
    internal static AutomationElement Find(AutomationElement window, string automationId)
    {
        var element = Retry.WhileNull(() => window.FindFirstDescendant(condition => condition.ByAutomationId(automationId)),
            TimeSpan.FromSeconds(10), throwOnTimeout: true, ignoreException: true,
            timeoutMessage: $"Missing UI element {automationId}.").Result;
        Assert.NotNull(element);
        return element;
    }

    /// <summary>Activates a sidebar tool once the shell has opened a workspace, whichever tool that workspace belongs to.</summary>
    internal static void SelectTool(Window window, string name)
    {
        var tools = Find(window, "InstalledTools").AsListBox();
        WaitFor(() => tools.SelectedItem is not null, "The shell opened its first workspace.");
        var tool = Assert.Single(tools.Items, item => item.Name == name);
        tool.Select();
        WaitFor(() => tool.IsSelected, $"The sidebar selected {name}.");
    }

    /// <summary>Finds a native dialog, such as a file picker or a message box, that the application has open.</summary>
    /// <remarks>
    /// UI Automation lists an owned dialog under the window that owns it, so the search starts there. The desktop is
    /// checked as well for a dialog that Windows shows without an owner.
    /// </remarks>
    internal static AutomationElement? FindDialog(Window window) =>
        window.FindFirstChild(condition => condition.ByClassName(NativeDialogClassName))
        ?? window.Automation.GetDesktop().FindFirstChild(condition =>
            condition.ByProcessId(window.Properties.ProcessId.Value).And(condition.ByClassName(NativeDialogClassName)));

    /// <summary>Waits for the application to open a native dialog.</summary>
    internal static AutomationElement WaitForDialog(Window window, string description)
    {
        var dialog = Retry.WhileNull(() => FindDialog(window), DialogTimeout, throwOnTimeout: true, ignoreException: true,
            timeoutMessage: $"Missing dialog: {description}.").Result;
        Assert.NotNull(dialog);
        return dialog;
    }

    /// <summary>Uses the native file dialog opened by a button to choose a unique test path.</summary>
    /// <remarks>
    /// When the path does not exist yet the dialog is a save, and the method waits for the file to be written.
    /// A path that already exists is being opened, so its existence afterwards would prove nothing.
    /// </remarks>
    internal static void ChooseFile(Window window, string buttonId, string path)
    {
        var saving = !File.Exists(path);
        var button = Find(window, buttonId).AsButton();
        WaitFor(() => button.IsEnabled, $"{buttonId} enabled");
        button.Invoke();

        var modal = WaitForDialog(window, $"file dialog for {buttonId}");
        var fileName = Retry.WhileNull(() =>
        {
            var host = modal.FindFirstDescendant(condition => condition.ByAutomationId("FileNameControlHost"));
            return host?.FindFirstDescendant(condition => condition.ByControlType(ControlType.Edit))
                ?? modal.FindFirstDescendant(condition => condition.ByAutomationId("1148").And(condition.ByControlType(ControlType.Edit)));
        }, DialogTimeout, throwOnTimeout: true, ignoreException: true,
            timeoutMessage: $"Missing file name field for {buttonId}.").Result;
        Assert.NotNull(fileName);
        fileName.Patterns.Value.Pattern.SetValue(path);
        Find(modal, "1").AsButton().Invoke();
        WaitFor(() => FindDialog(window) is null, $"{buttonId} dialog closed");
        if (saving)
        {
            WaitFor(() => File.Exists(path), $"File exists for {buttonId}");
        }
    }

    /// <summary>Waits for a visible workflow state and describes the expected state on failure.</summary>
    /// <remarks>
    /// A check that UI Automation abandons, for example because an element is closing or the application is
    /// briefly busy, counts as "not yet" and is tried again until the time limit.
    /// </remarks>
    internal static void WaitFor(Func<bool> condition, string expectation) =>
        Retry.WhileFalse(condition, TimeSpan.FromSeconds(10), throwOnTimeout: true, ignoreException: true,
            timeoutMessage: expectation);
}

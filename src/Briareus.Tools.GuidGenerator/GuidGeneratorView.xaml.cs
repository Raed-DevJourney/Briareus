using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Briareus.Tools.GuidGenerator;

/// <summary>Connects the user interface to local GUID generation, formatting, and export.</summary>
public partial class GuidGeneratorView : UserControl
{
    private Guid[] batch = [];
    private int batchVersion;
    private bool ready;

    /// <summary>Initializes the generator with a random GUID and its default representation.</summary>
    public GuidGeneratorView()
    {
        InitializeComponent();
        ready = true;
        Generate();
    }

    /// <summary>Gets whether the output is serialized as JSON.</summary>
    private bool IsJson => Layout.SelectedIndex == 1;

    /// <summary>Starts a new batch in response to an explicit generation action.</summary>
    private void OnGenerate(object sender, RoutedEventArgs args) => Generate();

    /// <summary>Validates the requested count and replaces the current batch.</summary>
    private void Generate()
    {
        if (!int.TryParse(Count.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ||
            count is < 1 or > GuidBatch.MaximumCount)
        {
            SetStatus("Enter a whole-number count from 1 to 10,000. The previous batch is still available.", isError: true);
            Count.Focus();
            Count.SelectAll();
            return;
        }

        batchVersion = Version.SelectedIndex == 1 ? 7 : 4;
        batch = GuidBatch.Generate(count, batchVersion);
        UpdateOutput();
        SetStatus("Batch ready to copy or save.");
    }

    /// <summary>Reformats existing identifiers when a display option changes.</summary>
    private void OnFormatChanged(object sender, RoutedEventArgs args)
    {
        if (ready)
        {
            UpdateOutput();
            SetStatus("Output formatting updated.");
        }
    }

    /// <summary>Renders the current batch and its version information.</summary>
    private void UpdateOutput()
    {
        var representation = (Format.SelectedItem as ComboBoxItem)?.Tag as string ?? "D";
        Output.Text = GuidBatch.Render(batch, representation, Uppercase.IsChecked == true, IsJson);
        Output.ScrollToHome();
        BatchSummary.Text = $"{batch.Length:N0} {(batch.Length == 1 ? "identifier" : "identifiers")}  ·  Version {batchVersion}";
    }

    /// <summary>Copies the full formatted batch to the Windows clipboard.</summary>
    private void OnCopy(object sender, RoutedEventArgs args)
    {
        try
        {
            Clipboard.SetText(Output.Text);
            SetStatus("Copied the batch to the clipboard.");
        }
        catch (ExternalException)
        {
            SetStatus("The Windows clipboard is busy. Try copying again.", isError: true);
        }
    }

    /// <summary>Writes a snapshot of the formatted output to a user-selected file.</summary>
    private async void OnSave(object sender, RoutedEventArgs args)
    {
        var text = Output.Text;
        var dialog = new SaveFileDialog
        {
            Title = "Save generated GUIDs",
            FileName = "guids",
            DefaultExt = IsJson ? ".json" : ".txt",
            Filter = IsJson ? "JSON file (*.json)|*.json" : "Text file (*.txt)|*.txt",
            AddExtension = true,
            OverwritePrompt = true
        };
        var accepted = Window.GetWindow(this) is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (accepted != true)
        {
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            await WriteBatchAsync(dialog.FileName, text);
            SetStatus($"Saved {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"The file could not be saved.{Environment.NewLine}{exception.Message}", isError: true);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    /// <summary>Stages the UTF-8 export beside the destination before publishing it.</summary>
    private static async Task WriteBatchAsync(string destination, string text)
    {
        var directory = Path.GetDirectoryName(destination)!;
        var temporary = Path.Combine(directory, $".briareus-{Path.GetRandomFileName()}.tmp");
        var ownsTemporary = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                8192, FileOptions.Asynchronous))
            {
                ownsTemporary = true;
                await using var writer = new StreamWriter(stream);
                await writer.WriteAsync(text);
            }

            File.Move(temporary, destination, overwrite: true);
            ownsTemporary = false;
        }
        finally
        {
            if (ownsTemporary)
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>Displays and announces the latest result of an action.</summary>
    private void SetStatus(string message, bool isError = false)
    {
        Status.Text = message;
        Status.SetResourceReference(TextBlock.ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        UIElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}

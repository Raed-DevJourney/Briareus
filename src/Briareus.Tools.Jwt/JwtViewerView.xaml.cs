using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Briareus.Tools.Jwt;

/// <summary>Displays local, transient JWT inspection results in the workspace.</summary>
public partial class JwtViewerView : UserControl
{
    private const string PastePrompt = "Paste a compact JWT to decode it.";
    private static readonly TimeSpan DecodeDelay = TimeSpan.FromMilliseconds(220);

    private CancellationTokenSource? pendingDecode;
    private bool viewReady;

    /// <summary>Initializes the JWT viewer without persisting input.</summary>
    public JwtViewerView()
    {
        InitializeComponent();
        viewReady = true;
    }

    /// <summary>Decodes the current edit after typing pauses and discards superseded results.</summary>
    private async void OnTokenInputChanged(object sender, TextChangedEventArgs args)
    {
        if (!viewReady)
        {
            return;
        }

        CancelPendingDecode();
        JwtHeaderOutput.Clear();
        JwtPayloadOutput.Clear();

        var input = JwtTokenInput.Text;
        JwtClearButton.IsEnabled = input.Length > 0;
        if (input.Length > JwtDecoder.MaximumInputLength)
        {
            SetStatus(JwtDecoder.InputLimitError, "ErrorBrush");
            return;
        }

        if (string.IsNullOrWhiteSpace(input))
        {
            SetStatus(PastePrompt);
            return;
        }

        SetStatus("Decoding token…");
        using var operation = new CancellationTokenSource();
        pendingDecode = operation;
        try
        {
            await Task.Delay(DecodeDelay, operation.Token);
            var result = await Task.Run(() => JwtDecoder.Decode(input), operation.Token);
            if (!operation.IsCancellationRequested)
            {
                ShowResult(result);
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(pendingDecode, operation))
            {
                pendingDecode = null;
            }
        }
    }

    /// <summary>Clears token text when its workspace leaves the shell's content area.</summary>
    private void OnWorkspaceUnloaded(object sender, RoutedEventArgs args) => ClearToken();

    /// <summary>Clears token text and returns focus to the input.</summary>
    private void OnClearClicked(object sender, RoutedEventArgs args)
    {
        ClearToken();
        JwtTokenInput.Focus();
    }

    /// <summary>Clears the input and its edit history so the previous paste cannot be undone.</summary>
    private void ClearToken()
    {
        CancelPendingDecode();
        JwtTokenInput.IsUndoEnabled = false;
        JwtTokenInput.Clear();
        JwtTokenInput.IsUndoEnabled = true;
    }

    /// <summary>Cancels the pending operation without affecting a new edit.</summary>
    private void CancelPendingDecode()
    {
        var operation = pendingDecode;
        pendingDecode = null;
        operation?.Cancel();
    }

    /// <summary>Updates both output panels and the visible trust status.</summary>
    private void ShowResult(JwtDecodeResult result)
    {
        JwtHeaderOutput.Text = result.HeaderJson;
        JwtPayloadOutput.Text = result.PayloadJson;

        var (message, brush) = result.Kind switch
        {
            JwtTokenKind.Signed => ("Signature unverified. Treat decoded claims as untrusted.", "WarningBrush"),
            JwtTokenKind.Unsigned => ("Unsigned token. Treat decoded claims as untrusted.", "WarningBrush"),
            JwtTokenKind.Encrypted => ("Protected header decoded. Claims are encrypted.", "WarningBrush"),
            JwtTokenKind.Invalid => (result.Error ?? "This token could not be decoded.", "ErrorBrush"),
            _ => (PastePrompt, "SecondaryTextBrush")
        };
        SetStatus(message, brush);
    }

    /// <summary>Displays and announces the current token inspection state.</summary>
    private void SetStatus(string message, string brush = "SecondaryTextBrush")
    {
        JwtStatus.SetResourceReference(ForegroundProperty, brush);
        if (!string.Equals(JwtStatus.Text, message, StringComparison.Ordinal))
        {
            JwtStatus.Text = message;
            if (JwtStatus.Parent is ScrollViewer viewport)
            {
                viewport.ScrollToTop();
            }

            UIElementAutomationPeer.CreatePeerForElement(JwtStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}

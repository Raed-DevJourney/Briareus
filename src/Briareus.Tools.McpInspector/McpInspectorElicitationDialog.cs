using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Briareus.Tools.McpInspector;

/// <summary>Displays untrusted form elicitation as data and sends only validated, operator-approved values.</summary>
internal static class McpInspectorElicitationDialog
{
    /// <summary>Reviews one bounded form in a modal window. URL elicitation is declined.</summary>
    internal static ElicitResult Review(Window? owner, ElicitRequestParams? request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request is not { Mode: null or "form", RequestedSchema: not null })
        {
            return new ElicitResult { Action = "decline" };
        }

        var requestJson = JsonSerializer.SerializeToElement(request, McpJsonUtilities.DefaultOptions);
        JsonElement schema = requestJson.GetProperty("requestedSchema");
        var formSchema = McpInspectorActions.FormatResult(schema);
        if (formSchema.Length > 65_536 || request.Message.Length > 8192)
        {
            return new ElicitResult { Action = "decline" };
        }

        var dialog = CreateWindow(owner);
        var layout = new DockPanel { Margin = new Thickness(18) };
        dialog.Content = layout;
        var instructions = new TextBlock
        {
            Text = "The connected server asks for the following input. Submit only values you intend to share with that server.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        DockPanel.SetDock(instructions, Dock.Top);
        layout.Children.Add(instructions);
        var serverMessage = CreateTextBox(request.Message, "Server request", readOnly: true);
        serverMessage.MaxHeight = 95;
        DockPanel.SetDock(serverMessage, Dock.Top);
        layout.Children.Add(serverMessage);

        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        status.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        footer.Children.Add(status);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 7, 0, 0) };
        footer.Children.Add(buttons);
        var result = new ElicitResult();

        var fields = new Grid();
        fields.RowDefinitions.Add(new RowDefinition());
        fields.RowDefinitions.Add(new RowDefinition());
        layout.Children.Add(fields);
        AddField(fields, 0, "Requested schema", CreateTextBox(formSchema, "Requested schema", readOnly: true));
        var response = CreateTextBox("{}", "Response JSON", readOnly: false);
        AddField(fields, 1, "Response JSON", response);

        var approve = new Button { Content = "Submit form", ToolTip = "Send these values to the current MCP server", Margin = new Thickness(0, 0, 6, 0) };
        approve.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        approve.Click += (_, _) =>
        {
            try
            {
                result = new ElicitResult { Action = "accept", Content = ValidateResponse(schema, response.Text) };
                dialog.DialogResult = true;
            }
            catch (Exception error) when (error is JsonException or ArgumentException)
            {
                status.Text = error.Message;
                response.Focus();
            }
        };
        buttons.Children.Add(approve);
        var decline = new Button { Content = "Decline", ToolTip = "Tell the server you are declining this request", Margin = new Thickness(0, 0, 6, 0) };
        decline.Click += (_, _) =>
        {
            result = new ElicitResult { Action = "decline" };
            dialog.DialogResult = false;
        };
        buttons.Children.Add(decline);
        buttons.Children.Add(new Button { Content = "Cancel", ToolTip = "Cancel this request without submitting values", IsCancel = true });
        dialog.Loaded += (_, _) => response.Focus();

        using var registration = cancellationToken.Register(() => dialog.Dispatcher.BeginInvoke(() =>
        {
            if (dialog.IsVisible)
            {
                dialog.Close();
            }
        }));
        cancellationToken.ThrowIfCancellationRequested();
        dialog.ShowDialog();
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Parses the response, requires declared keys, and validates against the bounded local schema engine.</summary>
    internal static Dictionary<string, JsonElement> ValidateResponse(JsonElement schema, string text)
    {
        if (text.Length > 65_536)
        {
            throw new ArgumentException("The form response is too large.");
        }

        JsonElement parsed = McpInspectorActions.ReadParameters(text);
        if (McpInspectorSchema.ReadIssue(schema, parsed) is { } issue)
        {
            throw new ArgumentException(issue);
        }

        schema.TryGetProperty("properties", out var declaredProperties);
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in parsed.EnumerateObject())
        {
            if (declaredProperties.ValueKind != JsonValueKind.Object ||
                !declaredProperties.TryGetProperty(field.Name, out _) ||
                !fields.TryAdd(field.Name, field.Value.Clone()))
            {
                throw new ArgumentException("Use each declared form field only once.");
            }
        }

        return fields;
    }

    /// <summary>Creates a themed dialog within usable desktop bounds.</summary>
    private static Window CreateWindow(Window? owner)
    {
        var dialog = new Window
        {
            Title = "MCP form request",
            Width = 660,
            Height = Math.Min(530, SystemParameters.WorkArea.Height),
            MinHeight = 340,
            MinWidth = 400,
            ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        if (owner?.IsLoaded == true)
        {
            dialog.Owner = owner;
        }

        dialog.SetResourceReference(Control.BackgroundProperty, "AppBackgroundBrush");
        dialog.SetResourceReference(Control.ForegroundProperty, "PrimaryTextBrush");
        return dialog;
    }

    /// <summary>Creates a bounded plain-text editor for a request or response.</summary>
    private static TextBox CreateTextBox(string text, string name, bool readOnly)
    {
        var editor = new TextBox
        {
            Text = text,
            IsReadOnly = readOnly,
            AcceptsReturn = true,
            MaxLength = 65_536,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.Wrap,
            ToolTip = name
        };
        AutomationProperties.SetName(editor, name);
        return editor;
    }

    /// <summary>Adds a readable label to an elicitation field.</summary>
    private static void AddField(Grid fields, int row, string label, TextBox editor)
    {
        var panel = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
        Grid.SetRow(panel, row);
        var caption = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        DockPanel.SetDock(caption, Dock.Top);
        panel.Children.Add(caption);
        panel.Children.Add(editor);
        fields.Children.Add(panel);
    }
}

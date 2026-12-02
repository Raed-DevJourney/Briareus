using System.Text;
using Briareus.Tools.HtmlEditor;
using FlaUI.Core.AutomationElements;
using Microsoft.Playwright;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;
using static Microsoft.Playwright.Assertions;

namespace Briareus.UiTests;

/// <summary>Checks the packaged WPF workspace and the preview document in a real browser.</summary>
[Collection("Briareus desktop")]
public sealed class HtmlEditorWorkflowTests
{
    /// <summary>Checks independently editable HTML and CSS and the manual preview command.</summary>
    [DesktopFact]
    public void HtmlEditor_SeparatesSourcesAndRunsThePreview()
    {
        WithApp((window, _) =>
        {
            var tools = Find(window, "InstalledTools").AsListBox();
            Assert.Single(tools.Items, tool => tool.Name == "HTML/CSS Editor").Select();
            var status = Find(window, "HtmlEditorStatus");
            var run = Find(window, "HtmlEditorRun");
            WaitFor(() => run.IsEnabled, "The HTML/CSS browser preview initialized");

            var auto = Find(window, "HtmlEditorAutoPreview").AsCheckBox();
            if (auto.IsChecked == true)
            {
                auto.IsChecked = false;
            }

            const string html = "<main><h1>Briareus preview check</h1></main>";
            const string css = "h1 { color: rgb(35, 60, 90); }";
            Find(window, "HtmlEditorHtmlSource").Patterns.Value.Pattern.SetValue(html);
            Find(window, "HtmlEditorCssTab").AsTabItem().Select();
            var cssSource = Find(window, "HtmlEditorCssSource").Patterns.Value.Pattern;
            cssSource.SetValue(css);
            Assert.Equal(css, cssSource.Value.Value);

            run.AsButton().Invoke();
            WaitFor(() => status.Name.Contains("Preview updated", StringComparison.OrdinalIgnoreCase),
                "The preview completed after Run");
            Find(window, "HtmlEditorHtmlTab").AsTabItem().Select();
            Assert.Equal(html, Find(window, "HtmlEditorHtmlSource").Patterns.Value.Pattern.Value.Value);
            Assert.True(Find(window, "HtmlEditorExport").IsEnabled);
        }, discardUnsavedChanges: true);
    }

    /// <summary>Checks that the TypeScript tab reports a syntax error and relays errors from an explicit Run.</summary>
    [DesktopFact]
    public void HtmlEditor_FindsTypeScriptSyntaxAndRuntimeErrors()
    {
        WithApp((window, _) =>
        {
            var tools = Find(window, "InstalledTools").AsListBox();
            Assert.Single(tools.Items, tool => tool.Name == "HTML/CSS Editor").Select();
            var run = Find(window, "HtmlEditorRun");
            WaitFor(() => run.IsEnabled, "The script preview initialized");
            Find(window, "HtmlEditorTypeScriptTab").AsTabItem().Select();
            var editor = Find(window, "HtmlEditorTypeScriptSource").Patterns.Value.Pattern;
            editor.SetValue("const message: string = ;");

            var problems = Find(window, "HtmlEditorDiagnostics").AsListBox();
            WaitFor(() => problems.Items.Length > 0, "The syntax checker reported invalid TypeScript");

            editor.SetValue("const message: string = 'Briareus runtime check'; throw new Error(message);");
            var runScripts = Find(window, "HtmlEditorRunScripts").AsCheckBox();
            Assert.False(runScripts.IsChecked);
            runScripts.IsChecked = true;
            Find(window, "HtmlEditorScriptLanguage").AsComboBox().Select("TypeScript");
            run.AsButton().Invoke();
            var status = Find(window, "HtmlEditorStatus");
            WaitFor(() => status.Name.Contains("Briareus runtime check", StringComparison.Ordinal),
                "The explicitly run TypeScript reported its runtime error");
        }, discardUnsavedChanges: true);
    }

    /// <summary>Checks that the generated frame styles content at two widths and blocks active content and requests.</summary>
    [DesktopFact]
    public async Task HtmlEditorPreview_RendersResponsiveCssWithoutExecutingOrFetching()
    {
        const string html = """
            <main id="main">
              <h1>Preview sandbox</h1>
              <img src="https://preview-check.invalid/remote.png" alt="External asset">
            </main>
            <script>document.getElementById('main').dataset.scriptRan = 'yes';</script>
            """;
        const string css = """
            /* Preserve literal closing tags in the stylesheet: </style> */
            @import url('https://preview-check.invalid/remote.css');
            h1 { color: rgb(35, 60, 90); }
            @media (min-width: 680px) { h1 { color: rgb(90, 60, 35); } }
            """;

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 390, Height = 650 } });
        var attemptedRequests = 0;
        await page.RouteAsync("https://preview-check.invalid/**", route =>
        {
            Interlocked.Increment(ref attemptedRequests);
            return route.AbortAsync();
        });
        var previewDocument = HtmlEditorDocument.CreatePreview(html, css);
        var previewAddress = "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(previewDocument));
        await page.GotoAsync(previewAddress, new() { WaitUntil = WaitUntilState.DOMContentLoaded });

        var preview = page.FrameLocator("iframe");
        var heading = preview.GetByRole(AriaRole.Heading, new() { Name = "Preview sandbox" });
        await Expect(heading).ToHaveCSSAsync("color", "rgb(35, 60, 90)");
        await page.SetViewportSizeAsync(768, 650);
        await Expect(heading).ToHaveCSSAsync("color", "rgb(90, 60, 35)");
        Assert.Null(await preview.Locator("#main").GetAttributeAsync("data-script-ran"));

        const string script = """
            document.getElementById('main').dataset.explicitScript = 'yes';
            document.getElementById('main').dataset.localRtc = typeof window.RTCPeerConnection;
            fetch('https://preview-check.invalid/script-fetch').catch(() => {});
            throw new Error('Briareus script error relay');
            """;
        await page.AddInitScriptAsync("""
            if (window === window.top) {
              window.addEventListener('message', event => {
                if (event.data?.kind === 'briareusScriptError') window.testScriptError = event.data.message;
              });
            }
            """);
        previewDocument = HtmlEditorDocument.CreatePreview(html, css, script);
        previewAddress = "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(previewDocument));
        await page.GotoAsync(previewAddress, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var main = preview.Locator("#main");
        await Expect(main).ToHaveAttributeAsync("data-explicit-script", "yes");
        await Expect(main).ToHaveAttributeAsync("data-local-rtc", "undefined");
        Assert.Null(await main.GetAttributeAsync("data-script-ran"));
        await page.WaitForFunctionAsync("window.testScriptError?.includes('Briareus script error relay')");
        Assert.Equal(0, Volatile.Read(ref attemptedRequests));
    }
}

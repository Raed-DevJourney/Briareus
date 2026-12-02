using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace Briareus.UiTests;

/// <summary>Exercises the packaged editor and preview using Chromium and the desktop message protocol.</summary>
public sealed class MarkdownWebTests
{
    private const string EditorOrigin = "https://markdown.briareus.test";

    /// <summary>Verifies that rich formatting produces Markdown and unsupported documents keep their existing source.</summary>
    [DesktopFact]
    public async Task VisualEditor_GeneratesMarkdownAndPreservesSource()
    {
        await WithPageAsync(async page =>
        {
            await SendAsync(page, new { type = "load", markdown = "", revision = 1 });
            var editor = page.GetByRole(AriaRole.Textbox, new() { Name = "Formatted Markdown editor" });
            await editor.FillAsync("Release notes");
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Paragraph style" })
                .SelectOptionAsync(new SelectOptionValue { Label = "Heading 1" });
            await Expect(editor.Locator("h1")).ToHaveTextAsync("Release notes");

            var sourceTab = page.GetByRole(AriaRole.Tab, new() { Name = "Source" });
            var source = page.GetByRole(AriaRole.Textbox, new() { Name = "Markdown source" });
            await sourceTab.ClickAsync();
            await Expect(source).ToHaveValueAsync(new Regex("^# Release notes\\s*$"));
            await SendAsync(page, new { type = "snapshot", requestId = 1 });
            await page.WaitForFunctionAsync("""
                () => window.chrome.webview.messages.some(message => message.type === 'snapshot' &&
                    message.requestId === 1 && message.revision === 1 && message.markdown.startsWith('# Release notes'))
                """);

            await source.FillAsync("## Work in progress\n\nPlan **carefully**.");
            await source.PressAsync("Control+s");
            await page.WaitForFunctionAsync("""
                () => window.chrome.webview.messages.some(message => message.type === 'fileCommand' && message.command === 'save')
                """);
            var writeTab = page.GetByRole(AriaRole.Tab, new() { Name = "Write" });
            await writeTab.ClickAsync();
            await Expect(editor.Locator("h2")).ToHaveTextAsync("Work in progress");
            await Expect(editor.Locator("strong")).ToHaveTextAsync("carefully");

            const string advanced = "---\r\ntitle: Exact source\r\n---\r\n\r\nA document with front matter.\r\n";
            await SendAsync(page, new { type = "load", markdown = advanced, revision = 2 });
            await Expect(page.Locator("#source-only")).ToBeVisibleAsync();
            await sourceTab.ClickAsync();
            await Expect(source).ToHaveValueAsync(advanced.Replace("\r\n", "\n", StringComparison.Ordinal));
            await SendAsync(page, new { type = "snapshot", requestId = 2 });
            var snapshot = await page.WaitForFunctionAsync("""
                () => window.chrome.webview.messages.find(message => message.type === 'snapshot' && message.requestId === 2)
                """);
            Assert.Equal(advanced, await snapshot.EvaluateAsync<string>("message => message.markdown"));
            Assert.Equal(2, await snapshot.EvaluateAsync<int>("message => message.revision"));
        });
    }

    /// <summary>Checks compact margins, the ruler, and font and image persistence across editor modes.</summary>
    [DesktopFact]
    public async Task VisualEditor_PreservesRulerFontsAndEmbeddedImages()
    {
        const string imageSource = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNQmPP/PwAFVgK77S7+jgAAAABJRU5ErkJggg==";
        await WithPageAsync(async page =>
        {
            await page.SetViewportSizeAsync(880, 650);
            await SendAsync(page, new { type = "load", markdown = "# Hello", revision = 1 });
            var editor = page.GetByRole(AriaRole.Textbox, new() { Name = "Formatted Markdown editor" });
            await Expect(editor.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Hello");
            await Expect(editor).ToHaveCSSAsync("padding-left", "16px");
            await Expect(editor).ToHaveCSSAsync("padding-top", "12px");
            var fontSize = page.GetByRole(AriaRole.Combobox, new() { Name = "Font size" });
            await Expect(fontSize.Locator("option:checked")).ToHaveTextAsync("Default size");
            Assert.True(await fontSize.EvaluateAsync<bool>("""
                select => {
                    const natural = select.cloneNode(true);
                    Object.assign(natural.style, {
                        position: 'absolute', visibility: 'hidden', inlineSize: 'max-content',
                        minInlineSize: '0', maxInlineSize: 'none'
                    });
                    select.after(natural);
                    const fits = select.getBoundingClientRect().width >= natural.getBoundingClientRect().width;
                    natural.remove();
                    return fits;
                }
                """), "The font size dropdown has room for its text and native arrow on a narrow toolbar.");
            await page.GetByRole(AriaRole.Slider, new() { Name = "Left margin" }).PressAsync("Shift+ArrowRight");
            await Expect(editor).ToHaveCSSAsync("padding-left", "26px");

            await editor.PressAsync("Control+a");
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Font family" }).SelectOptionAsync("georgia");
            await fontSize.SelectOptionAsync("24");
            await page.GetByLabel("Font color").FillAsync("#ffbf80");
            await Expect(editor.Locator("[data-briareus-font]")).ToHaveCSSAsync("color", "rgb(255, 191, 128)");

            await editor.PressAsync("End");
            await editor.PressAsync("Enter");
            await page.GetByRole(AriaRole.Button, new() { Name = "Insert image" }).ClickAsync();
            var request = await page.WaitForFunctionAsync("""
                () => window.chrome.webview.messages.find(message => message.type === 'pickImage' && message.revision === 1)
                """);
            var requestId = await request.EvaluateAsync<int>("message => message.requestId");
            await SendAsync(page, new { type = "imageSelected", requestId, revision = 1, source = imageSource, name = "pixel" });
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Insert image" });
            await dialog.GetByLabel("Alternative text").FillAsync("Status icon");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Insert", Exact = true }).ClickAsync();
            await Expect(editor.GetByRole(AriaRole.Img, new() { Name = "Status icon" })).ToBeVisibleAsync();

            await page.GetByRole(AriaRole.Tab, new() { Name = "Source" }).ClickAsync();
            var saved = await page.GetByRole(AriaRole.Textbox, new() { Name = "Markdown source" }).InputValueAsync();
            Assert.Contains("<!-- briareus-margins left=26 right=16 -->", saved, StringComparison.Ordinal);
            Assert.Contains("family=georgia size=24 color=ffbf80", saved, StringComparison.Ordinal);
            Assert.Contains($"![Status icon]({imageSource})", saved, StringComparison.Ordinal);

            await SendAsync(page, new { type = "load", markdown = saved, revision = 2 });
            await page.GetByRole(AriaRole.Tab, new() { Name = "Write" }).ClickAsync();
            await Expect(editor).ToHaveCSSAsync("padding-left", "26px");
            await Expect(editor.GetByRole(AriaRole.Img, new() { Name = "Status icon" })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Preview" }).ClickAsync();
            var preview = page.Locator("#preview-content");
            await Expect(preview.Locator("[data-briareus-font]")).ToHaveCSSAsync("font-family", "Georgia, serif");
            await Expect(preview.Locator("[data-briareus-font]")).ToHaveCSSAsync("font-size", "32px");
            await Expect(preview.GetByRole(AriaRole.Img, new() { Name = "Status icon" })).ToBeVisibleAsync();
        });
    }

    /// <summary>Verifies Markdown formatting, offline Mermaid rendering, and graceful handling of invalid diagrams.</summary>
    [DesktopFact]
    public async Task Preview_RendersDiagramsAndRestrictsDocumentContent()
    {
        const string markdown = """
            # Release path

            **Ship safely** after review.

            ```mermaid
            flowchart LR
                A[Review] --> B[Publish]
            ```

            ```mermaid
            this is not supported Mermaid syntax
            ```

            <strong id="raw-html-probe">HTML in the source</strong>

            ![Untrusted remote image](https://untrusted.invalid/asset.png)
            """;

        await WithPageAsync(async page =>
        {
            await SendAsync(page, new { type = "load", markdown, revision = 1 });
            await page.GetByRole(AriaRole.Tab, new() { Name = "Preview" }).ClickAsync();
            var preview = page.Locator("#preview-content");
            await Expect(preview.GetByRole(AriaRole.Heading, new() { Name = "Release path" })).ToBeVisibleAsync();
            await Expect(preview.Locator("strong")).ToHaveTextAsync("Ship safely");
            await page.WaitForFunctionAsync("""
                () => {
                    const image = document.querySelector('figure.markdown-diagram img');
                    if (!image?.naturalWidth) return false;
                    const canvas = document.createElement('canvas');
                    canvas.width = image.naturalWidth;
                    canvas.height = image.naturalHeight;
                    const context = canvas.getContext('2d');
                    context.drawImage(image, 0, 0);
                    const { data } = context.getImageData(0, 0, canvas.width, canvas.height);
                    let paintedRows = 0;
                    for (let row = 0; row < canvas.height; row++) {
                        const start = row * canvas.width * 4;
                        for (let pixel = start + 3; pixel < start + canvas.width * 4; pixel += 4) {
                            if (data[pixel] > 64) {
                                paintedRows++;
                                break;
                            }
                        }
                    }
                    return paintedRows > 25 && paintedRows > canvas.height / 2;
                }
                """);
            await Expect(preview.Locator(".markdown-diagram-error")).ToBeVisibleAsync();
            await Expect(preview.Locator("#raw-html-probe, img[src^='https:']")).ToHaveCountAsync(0);
        });
    }

    /// <summary>Starts Edge and serves packaged content directly through intercepted local test requests.</summary>
    internal static async Task WithPageAsync(Func<IPage, Task> check)
    {
        var executable = Path.GetFullPath(DesktopFactAttribute.RequireExecutablePath());
        var assets = Path.Combine(Path.GetDirectoryName(executable)!, "Plugins", "markdown-editor", "Web");
        Assert.True(File.Exists(Path.Combine(assets, "index.html")), "The packaged Markdown editor entry page is missing.");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync();
        var externalRequests = new ConcurrentQueue<string>();
        await page.RouteAsync("**/*", route => ServeAssetAsync(route, assets, externalRequests));
        await page.AddInitScriptAsync("""
            window.chrome ??= {};
            const events = new EventTarget();
            const messages = [];
            window.chrome.webview = {
                messages,
                addEventListener: (...args) => events.addEventListener(...args),
                removeEventListener: (...args) => events.removeEventListener(...args),
                postMessage: message => messages.push(message),
                receive: data => events.dispatchEvent(new MessageEvent('message', { data }))
            };
            """);
        await page.GotoAsync($"{EditorOrigin}/index.html");
        await page.WaitForFunctionAsync("() => window.chrome.webview.messages.some(message => message.type === 'ready')");
        await check(page);
        Assert.Empty(externalRequests);
    }

    /// <summary>Sends a desktop-to-editor message without an installed WebView2 controller.</summary>
    internal static Task SendAsync(IPage page, object message) =>
        page.EvaluateAsync("message => window.chrome.webview.receive(message)", message);

    /// <summary>Serves asset bytes from the packaged app origin and blocks all other network requests.</summary>
    private static Task ServeAssetAsync(IRoute route, string assets, ConcurrentQueue<string> externalRequests)
    {
        if (!route.Request.Url.StartsWith($"{EditorOrigin}/", StringComparison.Ordinal))
        {
            externalRequests.Enqueue(route.Request.Url);
            return route.AbortAsync();
        }

        var relativePath = Uri.UnescapeDataString(new Uri(route.Request.Url).AbsolutePath.TrimStart('/'));
        var assetPath = Path.GetFullPath(relativePath, assets);
        var relativeAsset = Path.GetRelativePath(assets, assetPath);
        if (Path.IsPathRooted(relativeAsset) || relativeAsset == ".." ||
            relativeAsset.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) || !File.Exists(assetPath))
        {
            return route.FulfillAsync(new() { Status = 404 });
        }

        var contentType = Path.GetExtension(assetPath) switch
        {
            ".js" or ".mjs" => "text/javascript",
            ".css" => "text/css",
            ".html" => "text/html",
            ".svg" => "image/svg+xml",
            ".woff2" => "font/woff2",
            _ => "application/octet-stream"
        };
        return route.FulfillAsync(new() { Path = assetPath, ContentType = contentType });
    }
}

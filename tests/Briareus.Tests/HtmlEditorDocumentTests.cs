using System.IO;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Briareus.Tools.HtmlEditor;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies HTML and CSS composition, preview isolation, and bounded source file handling.</summary>
public sealed class HtmlEditorDocumentTests
{
    /// <summary>Checks that a markup fragment and its CSS are contained inside a sandboxed frame.</summary>
    [Fact]
    public void CreatePreview_ContainsSourceInSandboxedDocument()
    {
        const string html = """<h1>Editor &amp; preview</h1><p title="&quot; onload=&quot;marker">&lt;/iframe&gt;</p><script>void 0;</script>""";
        const string css = "h1 { color: rebeccapurple; }";

        using var shell = new HtmlParser().ParseDocument(HtmlEditorDocument.CreatePreview(html, css));
        var frame = Assert.Single(shell.QuerySelectorAll("iframe"));
        Assert.Equal("", frame.GetAttribute("sandbox"));
        Assert.Equal("no-referrer", frame.GetAttribute("referrerpolicy"));
        Assert.Null(frame.GetAttribute("src"));
        Assert.Null(shell.QuerySelector("h1, script, [onload]"));
        Assert.Contains("frame-src about:", ReadContentPolicy(shell), StringComparison.Ordinal);
        Assert.Equal("off", shell.QuerySelector("meta[http-equiv=x-dns-prefetch-control]")?.GetAttribute("content"));

        using var page = new HtmlParser().ParseDocument(Assert.IsType<string>(frame.GetAttribute("srcdoc")));
        Assert.Equal("html", page.Doctype.Name);
        Assert.Equal("Editor & preview", page.QuerySelector("h1")?.TextContent);
        Assert.Equal("</iframe>", page.QuerySelector("p")?.TextContent);
        Assert.Equal("\" onload=\"marker", page.QuerySelector("p")?.GetAttribute("title"));
        Assert.Contains(css, page.Head?.QuerySelector("style")?.TextContent, StringComparison.Ordinal);

        var policy = ReadContentPolicy(page);
        Assert.Contains("default-src 'none'", policy, StringComparison.Ordinal);
        Assert.Contains("script-src 'none'", policy, StringComparison.Ordinal);
        Assert.Contains("base-uri 'none'", policy, StringComparison.Ordinal);
        Assert.Contains("form-action 'none'", policy, StringComparison.Ordinal);
        Assert.Contains("frame-src 'none'", policy, StringComparison.Ordinal);
        Assert.Contains("img-src data:", policy, StringComparison.Ordinal);
    }

    /// <summary>Checks that preview omits automatic redirects and resource hints while standalone export retains them.</summary>
    [Fact]
    public void CreatePreview_RemovesSpeculationHintsAndMetaRefresh()
    {
        const string html = """
            <!doctype html>
            <head>
              <title>Test page</title>
              <meta http-equiv="refresh" content="0; url=https://example.invalid/">
              <meta http-equiv="x-dns-prefetch-control" content="on">
              <link rel="preconnect" href="https://example.invalid/">
              <link rel="alternate DNS-PREFETCH" href="https://example.invalid/">
              <link rel="stylesheet" href="local.css">
            </head>
            <body><h1>Preview</h1></body>
            """;

        using var shell = new HtmlParser().ParseDocument(HtmlEditorDocument.CreatePreview(html, ""));
        var frame = Assert.Single(shell.QuerySelectorAll("iframe"));
        using var page = new HtmlParser().ParseDocument(Assert.IsType<string>(frame.GetAttribute("srcdoc")));
        Assert.Null(page.QuerySelector("meta[http-equiv=refresh]"));
        var dnsPolicy = Assert.Single(page.QuerySelectorAll("meta[http-equiv=x-dns-prefetch-control]"));
        Assert.Equal("off", dnsPolicy.GetAttribute("content"));
        var link = Assert.Single(page.QuerySelectorAll("link"));
        Assert.Equal("local.css", link.GetAttribute("href"));

        using var exported = new HtmlParser().ParseDocument(HtmlEditorDocument.ExportStandalone(html, ""));
        Assert.NotNull(exported.QuerySelector("meta[http-equiv=refresh]"));
        Assert.Equal("on", exported.QuerySelector("meta[http-equiv=x-dns-prefetch-control]")?.GetAttribute("content"));
        Assert.Equal(3, exported.QuerySelectorAll("link").Length);
    }

    /// <summary>Checks that standalone export preserves the document type, head, and original body.</summary>
    [Fact]
    public void ExportStandalone_PreservesFullDocumentAndRelativeCss()
    {
        const string html = """
            <!doctype html SYSTEM "about:legacy-compat">
            <html lang="fr">
            <head><meta charset="windows-1252"><title>Café</title></head>
            <body><main>Démo</main></body>
            </html>
            """;
        const string css = "main { background-image: url('./café.svg'); }";
        var export = HtmlEditorDocument.ExportStandalone(html, css);

        using var document = new HtmlParser().ParseDocument(export);
        Assert.Equal("about:legacy-compat", document.Doctype.SystemIdentifier);
        Assert.Equal("fr", document.DocumentElement.GetAttribute("lang"));
        Assert.Equal("Café", document.Title);
        Assert.Equal("Démo", document.QuerySelector("main")?.TextContent);
        Assert.Equal("utf-8", Assert.Single(document.QuerySelectorAll("meta[charset]")).GetAttribute("charset"));
        Assert.Equal(css, document.Head?.QuerySelector("style")?.TextContent.Trim());
        Assert.Null(document.QuerySelector("iframe, meta[http-equiv=Content-Security-Policy]"));
        Assert.Equal(export, HtmlEditorDocument.ExportStandalone(html, css));
    }

    /// <summary>Checks that a CSS string containing an HTML closing tag retains its literal bytes.</summary>
    [Fact]
    public void ExportStandalone_UsesDataStylesheetForLiteralClosingTag()
    {
        const string css = """p::after { content: "</STYLE><h2>still CSS</h2>"; }""";
        const string prefix = "data:text/css;charset=utf-8;base64,";
        using var document = new HtmlParser().ParseDocument(HtmlEditorDocument.ExportStandalone("<p>Note</p>", css));

        Assert.Null(document.QuerySelector("h2, style"));
        var link = Assert.Single(document.QuerySelectorAll("link[rel=stylesheet]"));
        var href = Assert.IsType<string>(link.GetAttribute("href"));
        Assert.StartsWith(prefix, href, StringComparison.Ordinal);
        var original = Encoding.UTF8.GetString(Convert.FromBase64String(href[prefix.Length..]));
        Assert.Equal(css, original);
    }

    /// <summary>Checks that both editor input sizes are validated before composition.</summary>
    [Fact]
    public void Composition_RejectsOversizedSource()
    {
        var oversized = new string('x', HtmlEditorDocument.MaxSourceCharacters + 1);
        Assert.Throws<InvalidDataException>(() => HtmlEditorDocument.CreatePreview(oversized, ""));
        Assert.Throws<InvalidDataException>(() => HtmlEditorDocument.ExportStandalone("", oversized));
    }

    /// <summary>Checks that deeply nested input is stopped before the markup formatter runs.</summary>
    [Fact]
    public void Composition_RejectsDeepNesting()
    {
        var nested = string.Concat(Enumerable.Repeat("<div>", 600)) + "Deep markup" + string.Concat(Enumerable.Repeat("</div>", 600));
        var previewError = Assert.Throws<InvalidDataException>(() => HtmlEditorDocument.CreatePreview(nested, ""));
        var exportError = Assert.Throws<InvalidDataException>(() => HtmlEditorDocument.ExportStandalone(nested, ""));
        Assert.Contains("nested elements", previewError.Message, StringComparison.Ordinal);
        Assert.Equal(previewError.Message, exportError.Message);
    }

    /// <summary>Checks that HTML escaping cannot exceed the preview transport bound.</summary>
    [Fact]
    public void CreatePreview_RejectsOversizedTransport()
    {
        var source = new string('&', HtmlEditorDocument.MaxSourceCharacters);
        Assert.Throws<InvalidDataException>(() => HtmlEditorDocument.CreatePreview(source, ""));
    }

    /// <summary>Checks that reading accepts UTF-8 BOMs and saving replaces a previous file with exact content.</summary>
    [Fact]
    public async Task SourceFiles_RoundTripUtf8AndPreserveLineEndings()
    {
        var directory = Directory.CreateTempSubdirectory("Briareus-Html-Tests-");
        try
        {
            var path = Path.Combine(directory.FullName, "source.html");
            const string original = "<h1>Café 東京</h1>\r\n";
            var utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            await File.WriteAllTextAsync(path, original, utf8WithBom);
            Assert.Equal(original, await HtmlEditorDocument.ReadSourceAsync(path));

            const string edited = "<h1>Changes saved 💡</h1>\n\n";
            await HtmlEditorDocument.WriteSourceAsync(path, edited);
            Assert.Equal(Encoding.UTF8.GetBytes(edited), await File.ReadAllBytesAsync(path));
            Assert.Equal(edited, await HtmlEditorDocument.ReadSourceAsync(path));
            Assert.Single(directory.GetFiles());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Checks that invalid UTF-8 and files exceeding the character limit are rejected.</summary>
    [Fact]
    public async Task ReadSource_RejectsInvalidUtf8AndOversizedText()
    {
        var directory = Directory.CreateTempSubdirectory("Briareus-Html-Tests-");
        try
        {
            var path = Path.Combine(directory.FullName, "source.css");
            await File.WriteAllBytesAsync(path, [0xC3, 0x28]);
            await Assert.ThrowsAsync<InvalidDataException>(() => HtmlEditorDocument.ReadSourceAsync(path));

            await File.WriteAllTextAsync(path, new string('a', HtmlEditorDocument.MaxSourceCharacters + 1));
            await Assert.ThrowsAsync<InvalidDataException>(() => HtmlEditorDocument.ReadSourceAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Gets the content of the first CSP declaration in a parsed preview document.</summary>
    private static string ReadContentPolicy(IDocument document) => Assert.IsType<string>(
        document.QuerySelector("meta[http-equiv=Content-Security-Policy]")?.GetAttribute("content"));
}

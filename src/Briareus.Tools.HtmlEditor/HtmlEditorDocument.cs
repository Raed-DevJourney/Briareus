using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Briareus.Tools.HtmlEditor;

/// <summary>Composes HTML and CSS for the local preview and manages source files.</summary>
internal static class HtmlEditorDocument
{
    /// <summary>Gets the maximum number of UTF-16 code units accepted by either editor.</summary>
    internal const int MaxSourceCharacters = 250_000;

    /// <summary>Gets a starter page that demonstrates the responsive viewport controls.</summary>
    internal const string StarterHtml = """
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>Responsive layout workshop</title>
        </head>
        <body>
          <main class="workshop">
            <header class="intro">
              <h1>Build a responsive layout</h1>
              <p>Change the preview width to see how the layout adapts.</p>
            </header>
            <section class="topics" aria-label="Workshop topics">
              <article>
                <h2>Structure</h2>
                <p>Use HTML to give your content a clear order.</p>
              </article>
              <article>
                <h2>Style</h2>
                <p>Use CSS to control spacing, color, and layout.</p>
              </article>
            </section>
          </main>
        </body>
        </html>
        """;

    /// <summary>Gets the stylesheet used by the starter page.</summary>
    internal const string StarterCss = """
        :root {
          color-scheme: dark;
          font-family: system-ui, sans-serif;
          color: #eef4ff;
          background: #101727;
        }

        body {
          margin: 0;
          padding: clamp(1.25rem, 6vw, 4rem);
        }

        .workshop { max-width: 52rem; margin: auto; }

        .intro {
          padding: clamp(1.25rem, 5vw, 3rem);
          border: 1px solid #375269;
          border-radius: 1.25rem;
          background: linear-gradient(135deg, #173c49, #192244 85%);
        }

        h1 { margin: 0; font-size: clamp(2rem, 7vw, 3.75rem); line-height: 1.08; }
        h2 { margin: 0; color: #a5eece; font-size: 1.2rem; }
        p { margin: .75rem 0 0; color: #c3d0e6; line-height: 1.6; }

        .topics {
          display: grid;
          grid-template-columns: repeat(2, 1fr);
          gap: .9rem;
          margin-top: .9rem;
        }

        .topics article {
          padding: 1.2rem;
          border: 1px solid #304059;
          border-radius: .9rem;
          background: #192337;
        }

        @media (max-width: 500px) {
          .topics { grid-template-columns: 1fr; }
        }
        """;

    private const int MaxSourceBytes = MaxSourceCharacters * 3 + 3;
    private const int MaxPreviewCharacters = 1_048_576;
    private const int MaxElementDepth = 512;
    private const string SharedPreviewPolicy = "default-src 'none'; script-src 'none'; style-src 'unsafe-inline' data:; img-src data:; object-src 'none'; base-uri 'none'; form-action 'none';";
    private const string InnerPreviewPolicy = SharedPreviewPolicy + " frame-src 'none';";
    private const string OuterPreviewPolicy = SharedPreviewPolicy + " frame-src about:;";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly char[] RelSeparators = [' ', '\t', '\n', '\r', '\f'];
    private static readonly HashSet<string> ResourceHints = new(StringComparer.OrdinalIgnoreCase)
    {
        "dns-prefetch", "modulepreload", "preconnect", "prefetch", "preload", "prerender"
    };

    /// <summary>Builds a trusted shell that renders author content inside a script-disabled sandbox.</summary>
    internal static string CreatePreview(string html, string css, string? script = null)
    {
        var nonce = HtmlScriptPreview.CreateNonce(script);
        var source = Compose(html, css, script, nonce, preview: true);
        var policy = HtmlScriptPreview.ApplyNonce(OuterPreviewPolicy, nonce);
        var sandbox = nonce is null ? string.Empty : "allow-scripts";
        var preview = $$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta http-equiv="Content-Security-Policy" content="{{policy}}">
              <meta http-equiv="x-dns-prefetch-control" content="off">
              <title>HTML and CSS preview</title>
              <style>
                html, body { height: 100%; margin: 0; overflow: hidden; background: white; }
                iframe { display: block; width: 100%; height: 100%; border: 0; }
              </style>
              {{HtmlScriptPreview.CreateErrorRelay(nonce)}}
            </head>
            <body>
              <iframe id="briareus-preview" title="Rendered HTML and CSS" sandbox="{{sandbox}}" referrerpolicy="no-referrer"
                srcdoc="{{WebUtility.HtmlEncode(source)}}"></iframe>
            </body>
            </html>
            """;

        if (preview.Length > MaxPreviewCharacters)
        {
            throw new InvalidDataException("The rendered preview exceeds the browser's size limit. Shorten the HTML or CSS and try again.");
        }

        return preview;
    }

    /// <summary>Combines the HTML and CSS into a complete UTF-8 document for use outside the preview.</summary>
    internal static string ExportStandalone(string html, string css, string? script = null) =>
        Compose(html, css, script, nonce: null, preview: false);

    /// <summary>Reads a bounded UTF-8 source file and accepts an optional UTF-8 byte order mark.</summary>
    internal static async Task<string> ReadSourceAsync(string path)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (!stream.CanSeek)
        {
            throw new InvalidDataException("Choose a regular HTML or CSS file.");
        }

        var length = stream.Length;
        if (length > MaxSourceBytes)
        {
            throw new InvalidDataException($"Source files are limited to {MaxSourceCharacters:N0} characters.");
        }

        var bytes = new byte[(int)length + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false).ConfigureAwait(false);
        if (count != length)
        {
            throw new IOException("The file changed while it was being read. Open it again to load the latest version.");
        }

        var sourceBytes = bytes.AsSpan(0, count);
        if (sourceBytes.StartsWith("\uFEFF"u8))
        {
            sourceBytes = sourceBytes[3..];
        }

        try
        {
            var text = Utf8.GetString(sourceBytes);
            ValidateSourceLength(text, "Source file");
            return text;
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("The file must contain valid UTF-8 text.", exception);
        }
    }

    /// <summary>Writes exact UTF-8 text to a sibling file before replacing the selected destination.</summary>
    internal static async Task WriteSourceAsync(string path, string contents)
    {
        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination) ?? throw new IOException("Choose a folder for the source file.");
        var temporary = Path.Combine(directory, $".briareus-{Guid.NewGuid():N}.tmp");
        var created = false;

        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
            {
                created = true;
                await using var writer = new StreamWriter(stream, Utf8, leaveOpen: true);
                await writer.WriteAsync(contents).ConfigureAwait(false);
            }

            File.Move(temporary, destination, overwrite: true);
            created = false;
        }
        catch (EncoderFallbackException exception)
        {
            throw new InvalidDataException("The source contains an invalid Unicode character and could not be saved as UTF-8.", exception);
        }
        finally
        {
            if (created)
            {
                DeleteTemporaryFile(temporary);
            }
        }
    }

    /// <summary>Builds a complete document from an HTML5 fragment or page and inserts the stylesheet in its head.</summary>
    private static string Compose(string html, string css, string? script, string? nonce, bool preview)
    {
        ValidateSourceLength(html, "HTML");
        ValidateSourceLength(css, "CSS");
        if (script is not null)
        {
            ValidateSourceLength(script, "Script");
        }

        // Keep the parser bounded, while preserving a level beyond our own limit for detection.
        var parser = new HtmlParser(new HtmlParserOptions { IsScripting = false, MaximumDepth = MaxElementDepth + 1 });
        using var document = parser.ParseDocument(html);
        var head = document.Head ?? throw new InvalidDataException("The HTML document could not be normalized.");
        PrepareDocument(document, preview);

        if (preview)
        {
            PrependHttpEquivalent(document, head, "x-dns-prefetch-control", "off");
            PrependHttpEquivalent(document, head, "Content-Security-Policy", HtmlScriptPreview.ApplyNonce(InnerPreviewPolicy, nonce));
        }

        AddUtf8Declaration(document, head);
        AddStylesheet(document, head, css);
        if (!string.IsNullOrWhiteSpace(script) && document.Body is { } body)
        {
            HtmlScriptPreview.InsertScript(document, body, script, nonce, preview);
        }

        using var output = new StringWriter(CultureInfo.InvariantCulture);
        if (document.Doctype is null)
        {
            output.Write("<!doctype html>\n");
        }

        document.ToHtml(output, HtmlMarkupFormatter.Instance);
        return output.ToString();
    }

    /// <summary>Places a browser directive before any authored content in the document head.</summary>
    private static void PrependHttpEquivalent(IDocument document, IElement head, string directive, string content)
    {
        var meta = document.CreateElement("meta");
        meta.SetAttribute("http-equiv", directive);
        meta.SetAttribute("content", content);
        head.InsertBefore(meta, head.FirstChild);
    }

    /// <summary>Validates document depth and removes speculative resource requests and redirects for preview.</summary>
    private static void PrepareDocument(INode document, bool preview)
    {
        var pending = new Stack<(INode Node, int ElementDepth)>();
        pending.Push((document, 0));
        while (pending.TryPop(out var entry))
        {
            var (node, elementDepth) = entry;
            if (elementDepth > MaxElementDepth)
            {
                throw new InvalidDataException($"HTML is limited to {MaxElementDepth} nested elements. Reduce the nesting depth and try again.");
            }

            if (preview && node is IElement element && IsPreviewHint(element))
            {
                element.Remove();
                continue;
            }

            foreach (var child in node.ChildNodes)
            {
                var childDepth = child is IElement ? elementDepth + 1 : elementDepth;
                pending.Push((child, childDepth));
            }

            if (node is IHtmlTemplateElement template)
            {
                pending.Push((template.Content, elementDepth));
            }
        }
    }

    /// <summary>Identifies author declarations that would trigger a redirect or speculative resource request.</summary>
    private static bool IsPreviewHint(IElement element)
    {
        if (element.LocalName == "meta" && element.GetAttribute("http-equiv")?.Trim() is { } directive)
        {
            return directive.Equals("refresh", StringComparison.OrdinalIgnoreCase) ||
                directive.Equals("x-dns-prefetch-control", StringComparison.OrdinalIgnoreCase);
        }

        return element.LocalName == "link" && element.GetAttribute("rel") is { } rel &&
            rel.Split(RelSeparators, StringSplitOptions.RemoveEmptyEntries).Any(ResourceHints.Contains);
    }

    /// <summary>Uses a single UTF-8 declaration that describes the generated page's encoding.</summary>
    private static void AddUtf8Declaration(IDocument document, IElement head)
    {
        foreach (var meta in head.QuerySelectorAll("meta[charset], meta[http-equiv]"))
        {
            if (meta.HasAttribute("charset") ||
                string.Equals(meta.GetAttribute("http-equiv")?.Trim(), "content-type", StringComparison.OrdinalIgnoreCase))
            {
                meta.Remove();
            }
        }

        var charset = document.CreateElement("meta");
        charset.SetAttribute("charset", "utf-8");
        head.InsertBefore(charset, head.FirstChild);
    }

    /// <summary>Adds CSS as inline text or uses a data URL when a literal closing tag would change the HTML structure.</summary>
    private static void AddStylesheet(IDocument document, IElement head, string css)
    {
        if (string.IsNullOrWhiteSpace(css))
        {
            return;
        }

        if (css.Contains("</style", StringComparison.OrdinalIgnoreCase))
        {
            var link = document.CreateElement("link");
            link.SetAttribute("rel", "stylesheet");
            link.SetAttribute("href", "data:text/css;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(css)));
            head.AppendChild(link);
            return;
        }

        var style = document.CreateElement("style");
        style.TextContent = $"\n{css}\n";
        head.AppendChild(style);
    }

    /// <summary>Rejects editor content that exceeds the bounded input size.</summary>
    private static void ValidateSourceLength(string text, string name)
    {
        if (text.Length > MaxSourceCharacters)
        {
            throw new InvalidDataException($"{name} is limited to {MaxSourceCharacters:N0} characters.");
        }
    }

    /// <summary>Attempts to clean up a partial write while preserving the original error.</summary>
    private static void DeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preserve the write error if the filesystem also rejects cleanup.
        }
    }
}

using System.Security.Cryptography;
using System.Text;
using AngleSharp.Dom;

namespace Briareus.Tools.HtmlEditor;

/// <summary>Transfers an explicitly selected script into a sandboxed preview document.</summary>
internal static class HtmlScriptPreview
{
    private const string NoScripts = "script-src 'none'";

    /// <summary>Creates a nonce unique to a rendered document when it contains a script.</summary>
    internal static string? CreateNonce(string? script) => string.IsNullOrWhiteSpace(script)
        ? null
        : Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));

    /// <summary>Authorizes only application-generated script elements in an interactive preview.</summary>
    internal static string ApplyNonce(string policy, string? nonce) => nonce is null
        ? policy
        : policy.Replace(NoScripts, $"script-src 'nonce-{nonce}'", StringComparison.Ordinal) + " webrtc 'block';";

    /// <summary>Relays a bounded set of errors from the known preview frame to the desktop host.</summary>
    internal static string CreateErrorRelay(string? nonce) => nonce is null ? string.Empty : $$"""
        <script nonce="{{nonce}}">
          (() => {
            let remaining = 12;
            window.addEventListener('message', event => {
              const frame = document.getElementById('briareus-preview');
              const report = event.data;
              if (!frame || event.source !== frame.contentWindow || event.origin !== 'null' || !report ||
                  report.kind !== 'briareusScriptError' || typeof report.message !== 'string' || remaining <= 0) return;

              remaining--;
              const number = value => Number.isInteger(value) && value > 0 ? value : 0;
              window.chrome?.webview?.postMessage({ kind: report.kind, message: report.message.slice(0, 500),
                                                  line: number(report.line), column: number(report.column) });
            });
          })();
        </script>
        """;

    /// <summary>Adds the user script after the source markup, retaining literal closing tags safely.</summary>
    internal static void InsertScript(IDocument document, IElement body, string source, string? nonce, bool preview)
    {
        var script = document.CreateElement("script");
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(source));
        if (preview)
        {
            script.SetAttribute("nonce", nonce!);
            script.TextContent = $$"""
                (() => {
                  const nonce = document.currentScript.nonce;
                  for (const name of ['RTCPeerConnection', 'webkitRTCPeerConnection', 'RTCIceTransport',
                                      'RTCIceGatherer', 'RTCDtlsTransport']) {
                    if (name in globalThis && Object.getOwnPropertyDescriptor(globalThis, name)?.configurable !== false) {
                      Object.defineProperty(globalThis, name, { value: undefined, writable: false, configurable: false });
                    }
                  }
                  const report = (message, line = 0, column = 0) => window.parent.postMessage({
                    kind: 'briareusScriptError', message: message.slice(0, 500), line, column
                  }, '*');
                  window.addEventListener('error', event => {
                    if (typeof event.message === 'string' && event.message) {
                      report(event.message, event.lineno, event.colno);
                    }
                  });
                  window.addEventListener('unhandledrejection', event => {
                    const reason = event.reason;
                    const message = typeof reason === 'string' ? reason : reason?.message;
                    report(typeof message === 'string' ? message : 'Unhandled promise rejection.');
                  });
                  const code = Uint8Array.from(atob('{{payload}}'), character => character.charCodeAt(0));
                  const author = document.createElement('script');
                  author.nonce = nonce;
                  author.textContent = new TextDecoder().decode(code);
                  document.body.append(author);
                })();
                """;
        }
        else
        {
            script.SetAttribute("src", $"data:text/javascript;charset=utf-8;base64,{payload}");
        }

        body.AppendChild(script);
    }
}

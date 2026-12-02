using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Briareus.Tools.HtmlEditor;

/// <summary>Checks local source and transpiles TypeScript using the bundled esbuild transform command.</summary>
internal static partial class HtmlScriptCompiler
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string CompilerPath = Path.Combine(
        Path.GetDirectoryName(typeof(HtmlScriptCompiler).Assembly.Location) ?? AppContext.BaseDirectory,
        "Compiler", "esbuild.exe");

    /// <summary>Checks one source file without bundling and returns either author source or browser JavaScript.</summary>
    internal static async Task<HtmlCompilationResult> CompileAsync(string source, HtmlSourceKind kind, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ct.ThrowIfCancellationRequested();

        var (fileName, loader) = kind switch
        {
            HtmlSourceKind.Css => ("styles.css", "css"),
            HtmlSourceKind.JavaScript => ("script.js", "js"),
            HtmlSourceKind.TypeScript => ("script.ts", "ts"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        if (source.Length > HtmlEditorDocument.MaxSourceCharacters)
        {
            return Failure(kind, $"Source is limited to {HtmlEditorDocument.MaxSourceCharacters:N0} characters.");
        }

        if (string.IsNullOrWhiteSpace(source))
        {
            return new HtmlCompilationResult(source, []);
        }

        if (!File.Exists(CompilerPath))
        {
            return Failure(kind, "The bundled source compiler is missing. Reinstall or rebuild Briareus.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(Timeout);

        try
        {
            var parsed = await TransformAsync(source, fileName, loader, validateClassicScript: false, deadline.Token)
                .ConfigureAwait(false);
            var diagnostics = ReadDiagnostics(parsed, source, fileName, kind, validateClassicScript: false);
            if (parsed.ExitCode != 0 || kind == HtmlSourceKind.Css)
            {
                return new HtmlCompilationResult(parsed.ExitCode == 0 ? source : string.Empty, diagnostics);
            }

            // The standalone transform first verifies balanced source. A block then rejects static
            // imports/exports. An export outside that block makes the parser reject top-level return.
            var scriptCheck = await TransformAsync("{\n" + source + "\n}\nexport {};", fileName, loader,
                validateClassicScript: true, deadline.Token).ConfigureAwait(false);
            var checks = ReadDiagnostics(scriptCheck, source, fileName, kind, validateClassicScript: true);
            var code = kind == HtmlSourceKind.TypeScript ? parsed.Output : source;
            return new HtmlCompilationResult(scriptCheck.ExitCode == 0 ? code : string.Empty,
                diagnostics.Concat(checks).Distinct().ToArray());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Failure(kind, "The source check timed out. Shorten the source or try Run again.");
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Failure(kind, "The bundled source compiler could not run. Reinstall or rebuild Briareus.");
        }
    }

    /// <summary>Runs a single fixed transform with the author input isolated on standard input.</summary>
    private static async Task<CompilerResponse> TransformAsync(string source, string fileName, string loader,
        bool validateClassicScript, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo
        {
            FileName = CompilerPath,
            WorkingDirectory = Path.GetDirectoryName(CompilerPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8
        };

        foreach (var argument in new[] { "--color=false", "--log-level=warning", "--log-limit=40", "--log-style=visualstudio",
                     "--charset=utf8", $"--sourcefile={fileName}", $"--loader={loader}" })
        {
            start.ArgumentList.Add(argument);
        }

        if (loader == "css")
        {
            start.ArgumentList.Add("--log-override:css-syntax-error=error");
        }
        else
        {
            start.ArgumentList.Add(loader == "ts" ? "--target=es2022" : "--target=esnext");
            start.ArgumentList.Add(validateClassicScript ? "--format=iife" : "--format=esm");
        }

        if (validateClassicScript)
        {
            start.ArgumentList.Add("--log-override:empty-import-meta=error");
            start.ArgumentList.Add("--log-override:commonjs-variable-in-esm=error");
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The compiler did not start.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        var completion = Task.WhenAll(output, errors, SendInputAsync(process.StandardInput, source, cancellationToken),
            process.WaitForExitAsync(cancellationToken));
        try
        {
            await completion.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new CompilerResponse(process.ExitCode, await output.ConfigureAwait(false), await errors.ConfigureAwait(false));
        }
        finally
        {
            await StopCompilerAsync(process).ConfigureAwait(false);
            if (!completion.IsCompletedSuccessfully)
            {
                // A timed-out pipe read can finish after the child has been stopped.
                _ = completion.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }

    /// <summary>Sends the source as UTF-8 and signals the end of the transform input.</summary>
    private static async Task SendInputAsync(StreamWriter input, string source, CancellationToken cancellationToken)
    {
        try
        {
            using (input)
            {
                await input.WriteAsync(source.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            // If the compiler closes the pipe early, its exit status and error output explain why.
        }
    }

    /// <summary>Stops only the child created for this transform when it is still running.</summary>
    private static async Task StopCompilerAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or TimeoutException)
        {
            // Preserve the original transform result if the child exits while it is being stopped.
        }
    }

    /// <summary>Parses the compiler's stable Visual Studio diagnostics and maps them to editor coordinates.</summary>
    private static IReadOnlyList<HtmlDiagnostic> ReadDiagnostics(CompilerResponse response, string source,
        string fileName, HtmlSourceKind kind, bool validateClassicScript)
    {
        var diagnostics = new List<HtmlDiagnostic>();
        var sourceLines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        using var reader = new StringReader(response.Errors);
        while (reader.ReadLine() is { } entry)
        {
            var match = LocatedDiagnostic().Match(entry);
            if (!match.Success || !string.Equals(match.Groups["file"].Value, fileName, StringComparison.Ordinal) ||
                !int.TryParse(match.Groups["line"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var line) ||
                !int.TryParse(match.Groups["column"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var column))
            {
                continue;
            }

            line = Math.Clamp(line - (validateClassicScript ? 1 : 0), 1, sourceLines.Length);
            var text = sourceLines[line - 1];
            var (editorColumn, length) = GetEditorLocation(text, column);
            var message = match.Groups["message"].Value;
            var warning = match.Groups["severity"].Value == "warning";
            if (validateClassicScript && !warning && message.StartsWith("Unexpected", StringComparison.Ordinal))
            {
                message = "Use a self-contained browser script without import or export declarations. " + message;
            }

            diagnostics.Add(new HtmlDiagnostic(kind, line, editorColumn, length, message, warning));
        }

        if (response.ExitCode != 0 && diagnostics.All(item => item.IsWarning))
        {
            diagnostics.Add(new HtmlDiagnostic(kind, 1, 1, 1, "The source compiler could not complete the check."));
        }

        return diagnostics;
    }

    /// <summary>Converts the compiler's one-based UTF-8 byte column to a UTF-16 editor column.</summary>
    private static (int Column, int Length) GetEditorLocation(string line, int byteColumn)
    {
        var offset = 0;
        var remaining = Math.Max(0, byteColumn - 1);
        foreach (var rune in line.EnumerateRunes())
        {
            if (remaining < rune.Utf8SequenceLength)
            {
                return (offset + 1, rune.Utf16SequenceLength);
            }

            remaining -= rune.Utf8SequenceLength;
            offset += rune.Utf16SequenceLength;
        }

        return (offset + 1, 1);
    }

    /// <summary>Returns a non-source-specific diagnostic when compilation cannot proceed.</summary>
    private static HtmlCompilationResult Failure(HtmlSourceKind kind, string message) =>
        new(string.Empty, [new HtmlDiagnostic(kind, 1, 1, 1, message)]);

    /// <summary>Matches a location, severity, and message in esbuild's Visual Studio log format.</summary>
    [GeneratedRegex(@"^(?<file>[^()]+)\((?<line>[0-9]+),(?<column>[0-9]+)\): (?<severity>error|warning) ES[0-9]+: (?<message>.+)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex LocatedDiagnostic();

    /// <summary>Captures all output from one transform invocation.</summary>
    /// <param name="ExitCode">The native compiler's exit code.</param>
    /// <param name="Output">The transformed output from standard output.</param>
    /// <param name="Errors">Diagnostic text from standard error.</param>
    private sealed record CompilerResponse(int ExitCode, string Output, string Errors);
}

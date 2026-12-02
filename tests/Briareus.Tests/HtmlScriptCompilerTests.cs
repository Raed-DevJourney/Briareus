using Briareus.Tools.HtmlEditor;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies the packaged browser-script compiler and its editor diagnostics.</summary>
public sealed class HtmlScriptCompilerTests
{
    /// <summary>Checks that valid JavaScript retains its source and script-level bindings.</summary>
    [Fact]
    public async Task CompileAsync_ValidJavaScriptPreservesOriginalSource()
    {
        const string source = "let greeting = 'Hello';\nconsole.log(greeting + ' export');";
        var result = await HtmlScriptCompiler.CompileAsync(source, HtmlSourceKind.JavaScript);

        Assert.Equal(source, result.Code);
        Assert.Empty(result.Diagnostics);
    }

    /// <summary>Checks that TypeScript becomes browser JavaScript without wrapping the author code in a module.</summary>
    [Fact]
    public async Task CompileAsync_TypeScriptErasesTypes()
    {
        const string source = "interface Topic { name: string }\nconst selected: Topic = { name: 'Markup' };\nconsole.log(selected.name);";
        var result = await HtmlScriptCompiler.CompileAsync(source, HtmlSourceKind.TypeScript);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("const selected =", result.Code, StringComparison.Ordinal);
        Assert.Contains("console.log(selected.name)", result.Code, StringComparison.Ordinal);
        Assert.DoesNotContain("interface", result.Code, StringComparison.Ordinal);
        Assert.DoesNotContain("require(", result.Code, StringComparison.Ordinal);
    }

    /// <summary>Checks one-based editor positions after Unicode and on a later CRLF line.</summary>
    [Fact]
    public async Task CompileAsync_MapsJavaScriptPositionsToUtf16()
    {
        const string lastLine = "const café = ;";
        var result = await HtmlScriptCompiler.CompileAsync("const valid = 1;\r\n" + lastLine, HtmlSourceKind.JavaScript);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(HtmlSourceKind.JavaScript, diagnostic.Kind);
        Assert.Equal(2, diagnostic.Line);
        Assert.Equal(lastLine.IndexOf(';') + 1, diagnostic.Column);
        Assert.False(diagnostic.IsWarning);
        Assert.Empty(result.Code);
    }

    /// <summary>Checks that CSS parser recovery is reported as a located syntax error.</summary>
    [Fact]
    public async Task CompileAsync_ReportsCssSyntaxErrors()
    {
        var result = await HtmlScriptCompiler.CompileAsync(".example { color red; }", HtmlSourceKind.Css);

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(HtmlSourceKind.Css, diagnostic.Kind);
        Assert.Equal(1, diagnostic.Line);
        Assert.True(diagnostic.Column > 1);
        Assert.False(diagnostic.IsWarning);
    }

    /// <summary>Checks that runtime module declarations fail without probing for dependencies.</summary>
    [Theory]
    [InlineData("import item from './module.js'; console.log(item);")]
    [InlineData("import './module.js';")]
    [InlineData("export const message = 'hello';")]
    [InlineData("export {};")]
    public async Task CompileAsync_RejectsModuleDeclarations(string script)
    {
        var result = await HtmlScriptCompiler.CompileAsync("const prior = 1;\n" + script, HtmlSourceKind.JavaScript);

        var diagnostic = Assert.Single(result.Diagnostics, item => !item.IsWarning);
        Assert.Equal(2, diagnostic.Line);
        Assert.Contains("self-contained browser script", diagnostic.Message, StringComparison.Ordinal);
        Assert.Empty(result.Code);
    }

    /// <summary>Checks that constructs illegal in a browser classic-script body report diagnostics.</summary>
    [Theory]
    [InlineData("return 1;")]
    [InlineData("await fetch('/resource');")]
    [InlineData("console.log(import.meta.url);")]
    public async Task CompileAsync_RejectsClassicScriptIncompatibilities(string script)
    {
        var result = await HtmlScriptCompiler.CompileAsync(script, HtmlSourceKind.JavaScript);

        Assert.Contains(result.Diagnostics, item => !item.IsWarning && item.Line == 1);
        Assert.Empty(result.Code);
    }

    /// <summary>Checks that cancellation is preserved before starting the native compiler.</summary>
    [Fact]
    public async Task CompileAsync_PropagatesCancellation()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HtmlScriptCompiler.CompileAsync("let valid = 1;", HtmlSourceKind.JavaScript, new CancellationToken(true)));
    }
}

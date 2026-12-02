namespace Briareus.Tools.HtmlEditor;

/// <summary>Identifies a source tab and its language.</summary>
internal enum HtmlSourceKind
{
    /// <summary>HTML document or fragment.</summary>
    Html,

    /// <summary>CSS stylesheet.</summary>
    Css,

    /// <summary>JavaScript source.</summary>
    JavaScript,

    /// <summary>TypeScript source.</summary>
    TypeScript
}

/// <summary>Identifies a source problem at a one-based editor location.</summary>
/// <param name="Kind">The affected source tab.</param>
/// <param name="Line">The one-based source line.</param>
/// <param name="Column">The one-based source column.</param>
/// <param name="Length">The length of the affected source range.</param>
/// <param name="Message">The diagnostic message.</param>
/// <param name="IsWarning">Whether the diagnostic is a warning.</param>
internal sealed record HtmlDiagnostic(HtmlSourceKind Kind, int Line, int Column, int Length, string Message, bool IsWarning = false);

/// <summary>Contains generated source and diagnostics for one compiler invocation.</summary>
/// <param name="Code">The source to use when compilation succeeds.</param>
/// <param name="Diagnostics">The source problems reported by the compiler.</param>
internal sealed record HtmlCompilationResult(string Code, IReadOnlyList<HtmlDiagnostic> Diagnostics);

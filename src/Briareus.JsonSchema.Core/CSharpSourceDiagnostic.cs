namespace Briareus.JsonSchema.Core;

/// <summary>A Roslyn error located in the original editor snapshot.</summary>
/// <param name="SourcePath">The original source key, or an empty string for a workspace-level error.</param>
/// <param name="Code">The compiler identifier, such as CS1002.</param>
/// <param name="Message">The compiler description without a file or location prefix.</param>
/// <param name="Offset">The zero-based UTF-16 start offset in that source.</param>
/// <param name="Length">The span's length in UTF-16 code units. Zero identifies an insertion point.</param>
/// <param name="Line">The one-based physical line, regardless of line directives.</param>
/// <param name="Column">The one-based UTF-16 column within that line.</param>
public sealed record CSharpSourceDiagnostic(string SourcePath, string Code, string Message, int Offset, int Length, int Line, int Column);

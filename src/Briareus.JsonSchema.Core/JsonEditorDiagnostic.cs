namespace Briareus.JsonSchema.Core;

/// <summary>Describes where the editor can show the first detected JSON problem.</summary>
/// <param name="Message">A readable explanation of the problem.</param>
/// <param name="Line">The one-based source line.</param>
/// <param name="Column">The one-based UTF-16 column on the source line.</param>
/// <param name="Offset">The zero-based UTF-16 offset from the start of the source.</param>
/// <param name="Length">The length of the marked range, or zero at the end of the source.</param>
public sealed record JsonEditorDiagnostic(string Message, int Line, int Column, int Offset, int Length);

using System.IO;
using ICSharpCode.AvalonEdit.Document;

namespace Briareus.Tools.JsonSchema;

/// <summary>Keeps a separate editor buffer, undo history, and caret for each C# source file or draft.</summary>
internal sealed class CSharpWorkspaceFile
{
    /// <summary>Creates an editing buffer from an imported file or an in-memory draft.</summary>
    internal CSharpWorkspaceFile(string sourcePath, string text, bool isDraft)
    {
        SourcePath = sourcePath;
        FileName = Path.GetFileName(sourcePath);
        DisplayName = FileName;
        IsDraft = isDraft;
        Buffer = new TextDocument(text);
        Buffer.UndoStack.MarkAsOriginalFile();
    }

    /// <summary>Gets the full imported path or the unique draft name Roslyn uses in diagnostics.</summary>
    internal string SourcePath { get; }

    /// <summary>Gets the basename used for suggested exports.</summary>
    internal string FileName { get; }

    /// <summary>Gets or sets the label shown in the workspace, with extra path information for duplicate names.</summary>
    public string DisplayName { get; set; }

    /// <summary>Gets the text document and its individual undo history.</summary>
    internal TextDocument Buffer { get; }

    /// <summary>Gets whether the source was created in Briareus.</summary>
    internal bool IsDraft { get; }

    /// <summary>Gets or sets the caret position to restore when the source is selected again.</summary>
    internal int CaretOffset { get; set; }

    /// <summary>Gets whether the buffer has changed since opening or successfully saving it.</summary>
    internal bool HasUnsavedChanges => !Buffer.UndoStack.IsOriginalFile;
}

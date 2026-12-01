using Briareus.JsonSchema.Core;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace Briareus.Tools.JsonSchema;

/// <summary>Supports structural indentation, undoable formatting, and inline JSON diagnostics.</summary>
public sealed class JsonInputEditor : CodeEditor
{
    private readonly JsonErrorAdornment errorAdornment;
    private TextDocument? observedDocument;

    /// <summary>Initializes the JSON editor's indentation, diagnostic layer, and document tracking.</summary>
    public JsonInputEditor()
    {
        Options.IndentationSize = JsonIndentationStrategy.Width;
        TextArea.IndentationStrategy = new JsonIndentationStrategy();
        errorAdornment = new JsonErrorAdornment(this);
        TextArea.TextView.BackgroundRenderers.Add(errorAdornment);
        DocumentChanged += AttachDocument;
        AttachDocument(this, EventArgs.Empty);
    }

    /// <summary>Gets whether the current edit contains a substantive change eligible for automatic formatting.</summary>
    internal bool IsAutomaticFormatCandidate { get; private set; }

    /// <summary>Shows an inline diagnostic on the current document, or removes the existing marker.</summary>
    internal void SetDiagnostic(JsonEditorDiagnostic? diagnostic)
    {
        errorAdornment.Diagnostic = diagnostic;
        TextArea.TextView.InvalidateLayer(errorAdornment.Layer);
    }

    /// <summary>Replaces the document as one undo step and restores the caret and selection at the same tokens.</summary>
    internal void ApplyFormat(string original, string formatted)
    {
        var selection = TextArea.Selection;
        var caretOffset = JsonEditorOperations.MapOffset(original, formatted, CaretOffset);
        var selectionStart = selection.IsEmpty ? caretOffset : MapPosition(selection.StartPosition.Location);
        var selectionEnd = selection.IsEmpty ? caretOffset : MapPosition(selection.EndPosition.Location);

        using (Document.RunUpdate())
        {
            // Assigning TextEditor.Text clears undo history. A document edit participates in its existing undo stack.
            Document.Replace(0, Document.TextLength, formatted);
            CaretOffset = caretOffset;
            TextArea.Selection = Selection.Create(TextArea, selectionStart, selectionEnd);
        }

        if (IsKeyboardFocusWithin)
        {
            TextArea.Caret.BringCaretToView();
        }

        int MapPosition(TextLocation location) =>
            JsonEditorOperations.MapOffset(original, formatted, Document.GetOffset(location));
    }

    /// <summary>Places focus at the reported character or insertion point.</summary>
    internal void GoTo(JsonEditorDiagnostic diagnostic)
    {
        var offset = Math.Clamp(diagnostic.Offset, 0, Document.TextLength);
        TextArea.Focus();
        TextArea.ClearSelection();
        CaretOffset = offset;
        TextArea.Caret.BringCaretToView();
    }

    /// <summary>Rebinds edit classification when AvalonEdit switches documents.</summary>
    private void AttachDocument(object? sender, EventArgs args)
    {
        if (observedDocument is not null)
        {
            observedDocument.UpdateStarted -= ResetEditClassification;
            observedDocument.Changing -= ClassifyEdit;
        }

        observedDocument = Document;
        if (observedDocument is not null)
        {
            observedDocument.UpdateStarted += ResetEditClassification;
            observedDocument.Changing += ClassifyEdit;
        }

        IsAutomaticFormatCandidate = true;
    }

    /// <summary>Starts classifying a group of document changes as one edit.</summary>
    private void ResetEditClassification(object? sender, EventArgs args) => IsAutomaticFormatCandidate = false;

    /// <summary>Exempts undo, redo, and small whitespace edits so auto-formatting does not interrupt editing.</summary>
    private void ClassifyEdit(object? sender, DocumentChangeEventArgs args)
    {
        if (!Document.UndoStack.AcceptChanges)
        {
            return;
        }

        const int largestIndentationEdit = 32;
        IsAutomaticFormatCandidate |= args.InsertionLength > largestIndentationEdit
            || args.RemovalLength > largestIndentationEdit
            || !string.IsNullOrWhiteSpace(args.InsertedText.Text)
            || !string.IsNullOrWhiteSpace(args.RemovedText.Text);
    }
}

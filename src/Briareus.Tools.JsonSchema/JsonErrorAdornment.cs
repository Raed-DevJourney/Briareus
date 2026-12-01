using System.Windows;
using System.Windows.Media;
using Briareus.JsonSchema.Core;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Briareus.Tools.JsonSchema;

/// <summary>Draws a wavy underline at the current JSON diagnostic, including an end-of-file insertion point.</summary>
internal sealed class JsonErrorAdornment(JsonInputEditor editor) : IBackgroundRenderer
{
    /// <summary>Gets or sets the diagnostic projected onto the editor.</summary>
    internal JsonEditorDiagnostic? Diagnostic { get; set; }

    /// <inheritdoc />
    public KnownLayer Layer => KnownLayer.Selection;

    /// <inheritdoc />
    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Diagnostic is not { } diagnostic || !textView.VisualLinesValid || textView.Document is not { } document)
        {
            return;
        }

        var offset = Math.Clamp(diagnostic.Offset, 0, document.TextLength);
        var length = Math.Clamp(diagnostic.Length, 0, document.TextLength - offset);
        var pen = new Pen(editor.TryFindResource("ErrorBrush") as Brush ?? Brushes.PaleVioletRed, 1.45);
        var segment = new TextSegment { StartOffset = offset, Length = length };
        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment, false))
        {
            DrawUnderline(drawingContext, pen, rect, textView.ActualWidth);
        }
    }

    /// <summary>Draws a short wave inside the visible part of each affected visual row.</summary>
    private static void DrawUnderline(DrawingContext drawing, Pen pen, Rect rect, double viewportWidth)
    {
        const double step = 2;
        const double minimumWidth = 8;
        var left = Math.Max(0, rect.Left);
        var right = Math.Min(viewportWidth, rect.Left + Math.Max(minimumWidth, rect.Width));
        if (right <= left)
        {
            return;
        }

        var baseline = rect.Bottom - 1;
        var wave = new StreamGeometry();
        using (var path = wave.Open())
        {
            path.BeginFigure(new Point(left, baseline), isFilled: false, isClosed: false);
            var crest = true;
            for (var x = left + step; x < right; x += step)
            {
                path.LineTo(new Point(x, baseline - (crest ? 2 : 0)), isStroked: true, isSmoothJoin: false);
                crest = !crest;
            }

            path.LineTo(new Point(right, baseline - (crest ? 2 : 0)), isStroked: true, isSmoothJoin: false);
        }

        drawing.DrawGeometry(null, pen, wave);
    }
}

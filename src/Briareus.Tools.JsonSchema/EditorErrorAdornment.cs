using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Briareus.Tools.JsonSchema;

/// <summary>Draws wavy underlines at editor diagnostics, including insertion points.</summary>
internal sealed class EditorErrorAdornment(CodeEditor editor) : IBackgroundRenderer
{
    /// <summary>Gets or sets the physical document spans to mark.</summary>
    internal IReadOnlyList<(int Offset, int Length)> Spans { get; set; } = [];

    /// <inheritdoc />
    public KnownLayer Layer => KnownLayer.Selection;

    /// <inheritdoc />
    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Spans.Count == 0 || !textView.VisualLinesValid || textView.Document is not { } document)
        {
            return;
        }

        var pen = new Pen(editor.TryFindResource("ErrorBrush") as Brush ?? Brushes.PaleVioletRed, 1.45);
        foreach (var span in Spans)
        {
            var offset = Math.Clamp(span.Offset, 0, document.TextLength);
            var length = Math.Clamp(span.Length, 0, document.TextLength - offset);
            var segment = new TextSegment { StartOffset = offset, Length = length };
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment, false))
            {
                DrawUnderline(drawingContext, pen, rect, textView.ActualWidth);
            }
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

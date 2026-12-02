using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Draws a high-contrast-aware line chart of recent ping latency.</summary>
public sealed class NetworkLatencyChart : FrameworkElement
{
    private const double LeftPadding = 72;
    private const double RightPadding = 12;
    private const double TopPadding = 15;
    private const double BottomPadding = 22;

    private NetworkProbeSample[] samples = [];

    /// <summary>Shows the selected device's sorted observations and updates the accessible summary.</summary>
    internal void SetSamples(NetworkProbeSample[] values)
    {
        if (samples.SequenceEqual(values))
        {
            return;
        }

        samples = values;
        var successful = values.Count(sample => sample.LatencyMilliseconds.HasValue);
        AutomationProperties.SetHelpText(this, successful == 0
            ? "No ping replies in the selected history."
            : $"Latency in milliseconds for {successful} ping replies. Read the history table for individual values.");
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var label = ResolveBrush("SecondaryTextBrush", SystemColors.WindowTextBrush);
        var border = ResolveBrush("BorderBrush", SystemColors.GrayTextBrush);
        var accent = ResolveBrush("AccentBrush", SystemColors.HighlightBrush);
        var width = ActualWidth - LeftPadding - RightPadding;
        var height = ActualHeight - TopPadding - BottomPadding;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (samples.Length == 0 || !samples.Any(sample => sample.LatencyMilliseconds.HasValue))
        {
            DrawText(drawingContext, "No ping latency readings yet", new Point(6, TopPadding), label);
            return;
        }

        var peakReading = samples.Max(sample => sample.LatencyMilliseconds.GetValueOrDefault());
        var chartMaximum = Math.Max(1d, peakReading);
        var baseline = TopPadding + height;
        var gridPen = new Pen(border, 1);
        drawingContext.DrawLine(gridPen, new Point(LeftPadding, TopPadding), new Point(LeftPadding + width, TopPadding));
        drawingContext.DrawLine(gridPen, new Point(LeftPadding, baseline), new Point(LeftPadding + width, baseline));
        DrawText(drawingContext, $"{chartMaximum:N0} ms", new Point(0, TopPadding - 7), label);
        DrawText(drawingContext, "0 ms", new Point(0, baseline - 7), label);
        var oldest = samples[0].Timestamp;
        var duration = (samples[^1].Timestamp - oldest).TotalSeconds;
        var line = new Pen(accent, 2);
        Point? previous = null;
        foreach (var sample in samples)
        {
            if (sample.LatencyMilliseconds is not { } latency)
            {
                previous = null;
                continue;
            }

            var position = duration > 0 ? (sample.Timestamp - oldest).TotalSeconds / duration : 0.5;
            var normalized = Math.Clamp(latency / chartMaximum, 0, 1);
            var next = new Point(LeftPadding + position * width, baseline - normalized * height);
            if (previous is { } point)
            {
                drawingContext.DrawLine(line, point, next);
            }

            drawingContext.DrawEllipse(accent, null, next, 2.6, 2.6);
            previous = next;
        }

        DrawText(drawingContext, "Oldest", new Point(LeftPadding, baseline + 3), label);
        DrawText(drawingContext, "Latest", new Point(LeftPadding + width - 32, baseline + 3), label);
    }

    /// <summary>Uses the current desktop theme brush for each rendered line or label.</summary>
    private Brush ResolveBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    /// <summary>Draws chart text using the current Windows DPI.</summary>
    private void DrawText(DrawingContext drawingContext, string text, Point point, Brush brush) =>
        drawingContext.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip), point);
}

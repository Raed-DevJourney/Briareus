using System.Windows;
using System.Windows.Media;

namespace Briareus.Tools.ColorStudio;

/// <summary>Identifies the geometric part of the color picker selected by the pointer.</summary>
internal enum PickerRegion
{
    None,
    Ring,
    Field
}

/// <summary>Shares picker geometry between the visual drawing and pointer hit testing.</summary>
/// <param name="Center">The center of the hue ring in device-independent pixels.</param>
/// <param name="Radius">The outer radius of the hue ring.</param>
/// <param name="Field">The bounds of the saturation and brightness field.</param>
internal readonly record struct PickerLayout(Point Center, double Radius, Rect Field)
{
    internal const double InnerRadiusRatio = 0.825;
    private const double FieldHalfSizeRatio = 0.52;

    /// <summary>Creates centered geometry within the current picker bounds.</summary>
    internal static PickerLayout Create(Size size)
    {
        var center = new Point(size.Width / 2, size.Height / 2);
        var radius = Math.Max(0, Math.Min(center.X, center.Y) - 8);
        var fieldHalfSize = FieldHalfSizeRatio * radius;
        var field = new Rect(center.X - fieldHalfSize, center.Y - fieldHalfSize, fieldHalfSize * 2, fieldHalfSize * 2);
        return new PickerLayout(center, radius, field);
    }

    /// <summary>Finds whether a point is on the hue ring or inside the draggable field.</summary>
    internal PickerRegion GetRegion(Point point)
    {
        if (Radius <= 0)
        {
            return PickerRegion.None;
        }

        if (Field.Contains(point))
        {
            return PickerRegion.Field;
        }

        var distance = (point - Center).Length;
        return distance >= Radius * InnerRadiusRatio - 2 && distance <= Radius + 2
            ? PickerRegion.Ring
            : PickerRegion.None;
    }
}

/// <summary>Draws the HSV fields and selection handles using resolution-independent WPF geometry.</summary>
internal static class ColorPickerDrawing
{
    private const double DrawingRadius = 100;
    private const double WheelStep = 2;
    private const double WheelSeamOverlap = 0.14;
    private static readonly DrawingImage HueWheel = CreateHueWheel();
    private static readonly Brush BrightnessGradient = CreateGradient(Color.FromArgb(0, 0, 0, 0), Colors.Black, vertical: true);
    private static readonly Pen HandleOutline = CreatePen(Brushes.Black, 3);
    private static readonly Pen HandleHighlight = CreatePen(Brushes.White, 2);

    /// <summary>Paints the circular hue scale, adjustable field, and visible focus indicators.</summary>
    internal static void Draw(DrawingContext context, PickerLayout layout, Brush surface, Brush border, Brush focus,
        double hue, double saturation, double brightness, SrgbColor color, bool keyboardFocused, bool hueFocused)
    {
        var center = layout.Center;
        var radius = layout.Radius;
        var field = layout.Field;
        var hueColor = SrgbColor.FromHsv(hue, 1, 1);
        var hueBrush = ToBrush(hueColor);
        var boundary = new Pen(border, 1);
        var focusPen = new Pen(focus, 2);

        context.DrawEllipse(surface, boundary, center, radius, radius);
        context.DrawImage(HueWheel, new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2));

        var inner = radius * PickerLayout.InnerRadiusRatio;
        context.DrawEllipse(null, boundary, center, inner, inner);
        context.DrawRoundedRectangle(CreateGradient(Colors.White, hueBrush.Color, vertical: false), null, field, 4, 4);
        context.DrawRoundedRectangle(BrightnessGradient, keyboardFocused && !hueFocused ? focusPen : boundary, field, 4, 4);

        if (keyboardFocused && hueFocused)
        {
            context.DrawEllipse(null, focusPen, center, radius + 4, radius + 4);
        }

        var huePoint = PointOnWheel(center, (radius + inner) / 2, hue);
        var fieldPoint = new Point(field.Left + field.Width * saturation, field.Top + field.Height * (1 - brightness));
        DrawHandle(context, huePoint, hueBrush, Math.Clamp((radius - inner) * 0.35, 4, 8));
        DrawHandle(context, fieldPoint, ToBrush(color), 6);
    }

    /// <summary>Draws a handle with light and dark rings so its location is visible on any selected color.</summary>
    private static void DrawHandle(DrawingContext context, Point point, Brush color, double radius)
    {
        context.DrawEllipse(color, HandleOutline, point, radius + 1.5, radius + 1.5);
        context.DrawEllipse(null, HandleHighlight, point, radius, radius);
    }

    /// <summary>Creates a frozen vector drawing of the complete hue ring.</summary>
    private static DrawingImage CreateHueWheel()
    {
        var center = new Point(DrawingRadius, DrawingRadius);
        var inner = DrawingRadius * PickerLayout.InnerRadiusRatio;
        var drawing = new DrawingGroup();

        using (var context = drawing.Open())
        {
            for (var angle = 0d; angle < 360; angle += WheelStep)
            {
                var wedge = CreateWedge(center, DrawingRadius, inner, angle, angle + WheelStep + WheelSeamOverlap);
                context.DrawGeometry(ToBrush(SrgbColor.FromHsv(angle + WheelStep / 2, 1, 1)), null, wedge);
            }
        }

        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    /// <summary>Creates a short arc segment between the wheel's inner and outer radii.</summary>
    private static StreamGeometry CreateWedge(Point center, double outer, double inner, double start, double end)
    {
        var wedge = new StreamGeometry();
        using (var path = wedge.Open())
        {
            path.BeginFigure(PointOnWheel(center, outer, start), isFilled: true, isClosed: true);
            path.ArcTo(PointOnWheel(center, outer, end), new Size(outer, outer), 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(PointOnWheel(center, inner, end), true, false);
            path.ArcTo(PointOnWheel(center, inner, start), new Size(inner, inner), 0, false, SweepDirection.Counterclockwise, true, false);
        }

        wedge.Freeze();
        return wedge;
    }

    /// <summary>Returns the point for a hue angle measured clockwise from the top of the circle.</summary>
    private static Point PointOnWheel(Point center, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return new Point(center.X + Math.Sin(radians) * radius, center.Y - Math.Cos(radians) * radius);
    }

    /// <summary>Creates a frozen gradient across one dimension of the color field.</summary>
    private static LinearGradientBrush CreateGradient(Color start, Color end, bool vertical)
    {
        var brush = new LinearGradientBrush(start, end, new Point(0, 0), vertical ? new Point(0, 1) : new Point(1, 0));
        brush.Freeze();
        return brush;
    }

    /// <summary>Creates a frozen WPF brush with the supplied sRGB channels.</summary>
    private static SolidColorBrush ToBrush(SrgbColor color)
    {
        var brush = new SolidColorBrush(Color.FromRgb(color.Red, color.Green, color.Blue));
        brush.Freeze();
        return brush;
    }

    /// <summary>Creates a frozen pen for the selection indicator.</summary>
    private static Pen CreatePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }
}

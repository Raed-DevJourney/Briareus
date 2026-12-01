using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Briareus.Desktop;

/// <summary>Draws a neon pointer halo and an animated click ripple inside the active dark workspace.</summary>
internal sealed class PointerGlow : Adorner, IDisposable
{
    private const double HaloRadius = 26;
    private const double RippleRadius = 17;
    private static readonly TimeSpan RippleDuration = TimeSpan.FromMilliseconds(290);
    private static readonly Brush HaloBrush = CreateHaloBrush();
    private static readonly Brush RippleBrush = CreateRippleBrush();
    private static readonly DoubleAnimation RippleExpansion = CreateRippleExpansion();
    private static readonly DoubleAnimation RippleFade = CreateRippleFade();

    private readonly Window window;
    private readonly FrameworkElement surface;
    private readonly AdornerLayer layer;
    private readonly Canvas canvas = new() { ClipToBounds = true };
    private readonly VisualCollection visuals;
    private readonly TranslateTransform haloPosition = new();
    private readonly TranslateTransform ripplePosition = new();
    private readonly ScaleTransform rippleScale = new();
    private readonly Ellipse halo;
    private readonly Ellipse ripple;
    private bool disposed;

    /// <summary>Builds the two non-interactive visuals and observes input routed through the workspace.</summary>
    private PointerGlow(Window window, FrameworkElement surface, AdornerLayer layer) : base(surface)
    {
        this.window = window;
        this.surface = surface;
        this.layer = layer;
        visuals = new VisualCollection(this);
        IsHitTestVisible = false;
        Focusable = false;

        halo = new Ellipse
        {
            Width = HaloRadius * 2,
            Height = HaloRadius * 2,
            Fill = HaloBrush,
            RenderTransform = haloPosition,
            Visibility = Visibility.Hidden
        };

        var rippleTransforms = new TransformGroup();
        rippleTransforms.Children.Add(rippleScale);
        rippleTransforms.Children.Add(ripplePosition);
        ripple = new Ellipse
        {
            Width = RippleRadius * 2,
            Height = RippleRadius * 2,
            Stroke = RippleBrush,
            StrokeThickness = 1.5,
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = rippleTransforms
        };

        canvas.Children.Add(halo);
        canvas.Children.Add(ripple);
        visuals.Add(canvas);

        surface.AddHandler(Mouse.MouseMoveEvent, new MouseEventHandler(OnPointerMoved), handledEventsToo: true);
        surface.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(OnPointerPressed), handledEventsToo: true);
        surface.MouseEnter += OnPointerMoved;
        surface.MouseLeave += OnPointerLeft;
        window.Deactivated += OnWindowDeactivated;
        SystemParameters.StaticPropertyChanged += OnSystemPreferencesChanged;
    }

    /// <summary>Attaches the pointer effect when the workspace's adorner layer is available.</summary>
    internal static PointerGlow? Attach(Window window, FrameworkElement surface)
    {
        if (AdornerLayer.GetAdornerLayer(surface) is not { } layer)
        {
            return null;
        }

        var effect = new PointerGlow(window, surface, layer);
        layer.Add(effect);
        return effect;
    }

    /// <inheritdoc />
    protected override int VisualChildrenCount => visuals?.Count ?? 0;

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => visuals[index];

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        canvas.Measure(constraint);
        return base.MeasureOverride(constraint);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        canvas.Arrange(new Rect(finalSize));
        return finalSize;
    }

    /// <summary>Stops active animations and removes the overlay and all workspace and system listeners.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        SystemParameters.StaticPropertyChanged -= OnSystemPreferencesChanged;
        window.Deactivated -= OnWindowDeactivated;
        surface.MouseLeave -= OnPointerLeft;
        surface.MouseEnter -= OnPointerMoved;
        surface.RemoveHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(OnPointerPressed));
        surface.RemoveHandler(Mouse.MouseMoveEvent, new MouseEventHandler(OnPointerMoved));
        Hide();
        layer.Remove(this);
    }

    /// <summary>Moves the cached halo to the mouse position in the workspace.</summary>
    private void OnPointerMoved(object sender, MouseEventArgs e) => TrackPointer(e, out _);

    /// <summary>Animates a short ring from a click while Windows animation is enabled.</summary>
    private void OnPointerPressed(object sender, MouseButtonEventArgs e)
    {
        if (!TrackPointer(e, out var point) || !SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        ripplePosition.X = point.X - RippleRadius;
        ripplePosition.Y = point.Y - RippleRadius;
        rippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, RippleExpansion);
        rippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, RippleExpansion);
        ripple.BeginAnimation(OpacityProperty, RippleFade);
    }

    /// <summary>Shows the halo only for mouse input within the active, dark, non-high-contrast workspace.</summary>
    private bool TrackPointer(MouseEventArgs e, out Point point)
    {
        point = default;
        if (e.StylusDevice is not null || !CanShowGlow ||
            (e.OriginalSource is Visual inputVisual && PresentationSource.FromVisual(inputVisual) != PresentationSource.FromVisual(surface)))
        {
            Hide();
            return false;
        }

        point = e.GetPosition(surface);
        if (!new Rect(surface.RenderSize).Contains(point))
        {
            Hide();
            return false;
        }

        haloPosition.X = point.X - HaloRadius;
        haloPosition.Y = point.Y - HaloRadius;
        halo.Visibility = Visibility.Visible;
        return true;
    }

    /// <summary>Gets whether the active window uses a dark background with Windows high contrast disabled.</summary>
    private bool CanShowGlow => window.IsActive && !SystemParameters.HighContrast &&
        window.Background is SolidColorBrush { Color: var color } &&
        0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B < 128;

    /// <summary>Clears pointer feedback when the mouse leaves the workspace.</summary>
    private void OnPointerLeft(object sender, MouseEventArgs e) => Hide();

    /// <summary>Clears pointer feedback when focus moves to a dialog or another window.</summary>
    private void OnWindowDeactivated(object? sender, EventArgs e) => Hide();

    /// <summary>Applies relevant accessibility setting changes on the window dispatcher.</summary>
    private void OnSystemPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation)))
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            ApplySystemPreferences();
        }
        else if (!Dispatcher.HasShutdownStarted)
        {
            _ = Dispatcher.InvokeAsync(ApplySystemPreferences);
        }
    }

    /// <summary>Hides the halo in high contrast and suppresses the ripple when motion is reduced.</summary>
    private void ApplySystemPreferences()
    {
        if (disposed)
        {
            return;
        }

        if (!CanShowGlow)
        {
            Hide();
        }
        else if (!SystemParameters.ClientAreaAnimation)
        {
            StopRipple();
        }
    }

    /// <summary>Hides the halo and ends its click feedback.</summary>
    private void Hide()
    {
        if (halo.Visibility == Visibility.Visible)
        {
            halo.Visibility = Visibility.Hidden;
            StopRipple();
        }
    }

    /// <summary>Removes the three finite animation clocks and restores the ring's transparent base state.</summary>
    private void StopRipple()
    {
        ripple.BeginAnimation(OpacityProperty, null);
        rippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        rippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }

    /// <summary>Creates the shared mint, cyan, and blue feathered glow.</summary>
    private static Brush CreateHaloBrush()
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(86, 68, 248, 221), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(65, 62, 227, 255), 0.24));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(25, 55, 153, 255), 0.63));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 55, 153, 255), 1));
        brush.Freeze();
        return brush;
    }

    /// <summary>Creates the shared mint outline for the click ripple.</summary>
    private static Brush CreateRippleBrush()
    {
        var brush = new SolidColorBrush(Color.FromRgb(136, 248, 232));
        brush.Freeze();
        return brush;
    }

    /// <summary>Creates the shared expansion timeline that eases out from the mouse position.</summary>
    private static DoubleAnimation CreateRippleExpansion()
    {
        var animation = new DoubleAnimation(0.55, 1.9, RippleDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        animation.Freeze();
        return animation;
    }

    /// <summary>Creates the shared fade timeline that returns the ripple to its transparent base state.</summary>
    private static DoubleAnimation CreateRippleFade()
    {
        var animation = new DoubleAnimation(0.82, 0, RippleDuration) { FillBehavior = FillBehavior.Stop };
        animation.Freeze();
        return animation;
    }
}

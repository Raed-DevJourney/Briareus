using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace Briareus.Tools.ColorStudio;

/// <summary>Lets users choose an sRGB color on a hue ring and a saturation and brightness field.</summary>
public sealed class ColorPicker : FrameworkElement
{
    private const double DesiredExtent = 256;
    private const string Instructions = "Choose a hue on the ring or saturation and brightness in the field. " +
        "Press H, S, or V to select hue, saturation, or brightness. Use the arrow keys to adjust and Shift for larger steps.";

    /// <summary>Identifies the selected color dependency property.</summary>
    public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register(
        nameof(SelectedColor), typeof(SrgbColor), typeof(ColorPicker),
        new FrameworkPropertyMetadata(new SrgbColor(0, 0, 0),
            FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedColorChanged));

    /// <summary>Identifies the routed event raised when the selected color changes.</summary>
    public static readonly RoutedEvent SelectedColorChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(SelectedColorChanged), RoutingStrategy.Bubble, typeof(RoutedPropertyChangedEventHandler<SrgbColor>), typeof(ColorPicker));

    private double hue;
    private double saturation;
    private double brightness;
    private bool applyingPickerColor;
    private PickerRegion dragRegion;
    private PickerChannel activeChannel;

    /// <summary>Creates a focusable color picker with keyboard and automation instructions.</summary>
    public ColorPicker()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = Cursors.Cross;
        ToolTip = Instructions;

        AutomationProperties.SetName(this, "Color picker");
        AutomationProperties.SetAutomationId(this, "ColorStudioPicker");
        AutomationProperties.SetHelpText(this, Instructions);
        UpdateAutomationChannel();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>Gets or sets the currently selected sRGB color.</summary>
    public SrgbColor SelectedColor
    {
        get => (SrgbColor)GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    /// <summary>Gets the exact hue, saturation, and brightness coordinates displayed by the picker.</summary>
    internal (double Hue, double Saturation, double Value) Hsv => (hue, saturation, brightness);

    /// <summary>Occurs when the displayed coordinates change, including changes that round to the same RGB color.</summary>
    internal event EventHandler? HsvChanged;

    /// <summary>Occurs when the selected sRGB color changes.</summary>
    public event RoutedPropertyChangedEventHandler<SrgbColor> SelectedColorChanged
    {
        add => AddHandler(SelectedColorChangedEvent, value);
        remove => RemoveHandler(SelectedColorChangedEvent, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) => new(
        Math.Min(DesiredExtent, availableSize.Width), Math.Min(DesiredExtent, availableSize.Height));

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new PickerAutomationPeer(this);

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

        var layout = PickerLayout.Create(RenderSize);
        if (layout.Radius <= 0)
        {
            return;
        }

        var surface = (Brush?)TryFindResource("EditorBackgroundBrush") ?? SystemColors.WindowBrush;
        var border = (Brush?)TryFindResource("ControlBorderBrush") ?? SystemColors.WindowTextBrush;
        var focus = (Brush?)TryFindResource("FocusBrush") ?? SystemColors.HighlightBrush;
        ColorPickerDrawing.Draw(drawingContext, layout, surface, border, focus, hue, saturation, brightness,
            SelectedColor, IsKeyboardFocused, activeChannel == PickerChannel.Hue);
    }

    /// <inheritdoc />
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var layout = PickerLayout.Create(RenderSize);
        var point = e.GetPosition(this);
        var region = layout.GetRegion(point);
        if (region == PickerRegion.None)
        {
            return;
        }

        Focus();
        SetActiveChannel(region == PickerRegion.Ring ? PickerChannel.Hue : PickerChannel.Saturation);
        if (CaptureMouse())
        {
            dragRegion = region;
        }

        ApplyPointer(layout, point, region);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragRegion != PickerRegion.None && e.LeftButton == MouseButtonState.Pressed)
        {
            ApplyPointer(PickerLayout.Create(RenderSize), e.GetPosition(this), dragRegion);
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (dragRegion != PickerRegion.None)
        {
            ApplyPointer(PickerLayout.Create(RenderSize), e.GetPosition(this), dragRegion);
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        dragRegion = PickerRegion.None;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var modifiers = Keyboard.Modifiers;
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.H:
                SetActiveChannel(PickerChannel.Hue);
                break;
            case Key.S:
                SetActiveChannel(PickerChannel.Saturation);
                break;
            case Key.V:
                SetActiveChannel(PickerChannel.Brightness);
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End:
                AdjustActiveChannel(e.Key, modifiers.HasFlag(ModifierKeys.Shift));
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>Applies a pointer position while keeping the captured region during a drag.</summary>
    private void ApplyPointer(PickerLayout layout, Point point, PickerRegion region)
    {
        if (layout.Radius <= 0)
        {
            return;
        }

        if (region == PickerRegion.Ring)
        {
            var offset = point - layout.Center;
            if (offset.LengthSquared > 0)
            {
                SetHsv(Math.Atan2(offset.X, -offset.Y) * 180 / Math.PI, saturation, brightness);
            }
        }
        else
        {
            var field = layout.Field;
            SetHsv(hue, (point.X - field.Left) / field.Width, 1 - (point.Y - field.Top) / field.Height);
        }
    }

    /// <summary>Updates the keyboard target and exposes the current component to assistive technology.</summary>
    private void SetActiveChannel(PickerChannel channel)
    {
        activeChannel = channel;
        UpdateAutomationChannel();
        InvalidateVisual();
    }

    /// <summary>Moves the active component by a small or large step or to one of its endpoints.</summary>
    private void AdjustActiveChannel(Key key, bool largeStep)
    {
        var direction = key is Key.Right or Key.Up ? 1 : -1;
        var hueStep = largeStep ? 15 : 1;
        var fieldStep = largeStep ? 0.1 : 0.01;

        switch (activeChannel)
        {
            case PickerChannel.Hue:
                SetHsv(key == Key.Home ? 0 : key == Key.End ? 359 : hue + direction * hueStep, saturation, brightness);
                break;
            case PickerChannel.Saturation:
                SetHsv(hue, key == Key.Home ? 0 : key == Key.End ? 1 : saturation + direction * fieldStep, brightness);
                break;
            case PickerChannel.Brightness:
                SetHsv(hue, saturation, key == Key.Home ? 0 : key == Key.End ? 1 : brightness + direction * fieldStep);
                break;
        }
    }

    /// <summary>Applies HSV interaction values without losing exact handle positions to RGB quantization.</summary>
    internal void SetHsv(double selectedHue, double selectedSaturation, double selectedBrightness)
    {
        var coordinates = (Hue: SrgbColor.NormalizeHue(selectedHue), Saturation: Math.Clamp(selectedSaturation, 0, 1),
            Value: Math.Clamp(selectedBrightness, 0, 1));
        if (Hsv == coordinates)
        {
            return;
        }

        var color = SrgbColor.FromHsv(coordinates.Hue, coordinates.Saturation, coordinates.Value);
        (hue, saturation, brightness) = coordinates;
        UpdateAutomationChannel();

        applyingPickerColor = true;
        try
        {
            SetCurrentValue(SelectedColorProperty, color);
        }
        finally
        {
            applyingPickerColor = false;
        }

        InvalidateVisual();
        HsvChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reports the active component and its value even for grayscale colors.</summary>
    private void UpdateAutomationChannel()
    {
        var status = activeChannel switch
        {
            PickerChannel.Saturation => $"Saturation {saturation:P0}",
            PickerChannel.Brightness => $"Brightness {brightness:P0}",
            _ => $"Hue {hue:0} degrees"
        };

        AutomationProperties.SetItemStatus(this, status);
    }

    /// <summary>Synchronizes externally assigned colors and sends notifications to the host and UI Automation.</summary>
    private static void OnSelectedColorChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var picker = (ColorPicker)sender;
        var oldColor = (SrgbColor)args.OldValue;
        var newColor = (SrgbColor)args.NewValue;
        var coordinatesChanged = false;

        if (!picker.applyingPickerColor)
        {
            var previous = picker.Hsv;
            var hsv = newColor.ToHsv();
            if (hsv.Saturation > 0)
            {
                picker.hue = hsv.Hue;
            }

            picker.saturation = hsv.Saturation;
            picker.brightness = hsv.Value;
            coordinatesChanged = picker.Hsv != previous;
            picker.UpdateAutomationChannel();
        }

        if (UIElementAutomationPeer.FromElement(picker) is PickerAutomationPeer peer)
        {
            peer.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, oldColor.ToHex(), newColor.ToHex());
        }

        picker.RaiseEvent(new RoutedPropertyChangedEventArgs<SrgbColor>(oldColor, newColor, SelectedColorChangedEvent));
        if (coordinatesChanged)
        {
            picker.HsvChanged?.Invoke(picker, EventArgs.Empty);
        }
    }

    /// <summary>Listens for changes to Windows contrast settings while the picker is attached.</summary>
    private void OnLoaded(object sender, RoutedEventArgs e) => SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;

    /// <summary>Removes the contrast listener when the host detaches the picker.</summary>
    private void OnUnloaded(object sender, RoutedEventArgs e) => SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;

    /// <summary>Redraws outlines after a Windows contrast setting changes.</summary>
    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
        {
            if (Dispatcher.CheckAccess())
            {
                InvalidateVisual();
            }
            else
            {
                _ = Dispatcher.InvokeAsync(InvalidateVisual);
            }
        }
    }

    /// <summary>Identifies the component managed by the keyboard.</summary>
    private enum PickerChannel
    {
        Hue,
        Saturation,
        Brightness
    }

    /// <summary>Exposes the picker's color code through the standard UI Automation Value pattern.</summary>
    private sealed class PickerAutomationPeer(ColorPicker picker) : FrameworkElementAutomationPeer(picker), IValueProvider
    {
        /// <inheritdoc />
        bool IValueProvider.IsReadOnly => !picker.IsEnabled;

        /// <inheritdoc />
        string IValueProvider.Value => picker.SelectedColor.ToHex();

        /// <inheritdoc />
        protected override string GetClassNameCore() => nameof(ColorPicker);

        /// <inheritdoc />
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        /// <inheritdoc />
        protected override string GetLocalizedControlTypeCore() => "color picker";

        /// <inheritdoc />
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);

        /// <inheritdoc />
        void IValueProvider.SetValue(string value)
        {
            if (!picker.IsEnabled)
            {
                throw new ElementNotEnabledException();
            }

            if (!SrgbColor.TryParse(value, out var color))
            {
                throw new ArgumentException("Enter a supported color value.", nameof(value));
            }

            picker.SetCurrentValue(SelectedColorProperty, color);
        }
    }
}

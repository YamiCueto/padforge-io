using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PadForge.Domain;

namespace PadForge.Desktop.Controls;

public partial class ControllerArtworkControl : UserControl
{
    public static readonly DependencyProperty LayoutIdProperty =
        DependencyProperty.Register(nameof(LayoutId), typeof(ControllerLayoutId), typeof(ControllerArtworkControl),
            new PropertyMetadata(ControllerLayoutId.Xbox360, OnArtworkOrStateChanged));

    public static readonly DependencyProperty LiveStateProperty =
        DependencyProperty.Register(nameof(LiveState), typeof(GamepadState), typeof(ControllerArtworkControl),
            new PropertyMetadata(GamepadState.Neutral, OnStateChanged));

    public static readonly DependencyProperty SelectedInputProperty =
        DependencyProperty.Register(nameof(SelectedInput), typeof(LogicalInput?), typeof(ControllerArtworkControl),
            new PropertyMetadata(null, OnStateChanged));

    public static readonly DependencyProperty RemappedInputsProperty =
        DependencyProperty.Register(nameof(RemappedInputs), typeof(IReadOnlySet<LogicalInput>), typeof(ControllerArtworkControl),
            new PropertyMetadata(null, OnStateChanged));

    public static readonly DependencyProperty CalloutTextProperty =
        DependencyProperty.Register(nameof(CalloutText), typeof(string), typeof(ControllerArtworkControl),
            new PropertyMetadata(null, OnStateChanged));

    public static readonly DependencyProperty IsInteractiveProperty =
        DependencyProperty.Register(nameof(IsInteractive), typeof(bool), typeof(ControllerArtworkControl),
            new PropertyMetadata(true, OnArtworkOrStateChanged));

    public static readonly DependencyProperty ShowAuxBarProperty =
        DependencyProperty.Register(nameof(ShowAuxBar), typeof(bool), typeof(ControllerArtworkControl),
            new PropertyMetadata(true, OnArtworkOrStateChanged));

    public static readonly DependencyProperty ShowCalloutProperty =
        DependencyProperty.Register(nameof(ShowCallout), typeof(bool), typeof(ControllerArtworkControl),
            new PropertyMetadata(true, OnStateChanged));

    public static readonly DependencyProperty SelectInputCommandProperty =
        DependencyProperty.Register(nameof(SelectInputCommand), typeof(ICommand), typeof(ControllerArtworkControl),
            new PropertyMetadata(null));

    private static readonly SolidColorBrush TransparentBrush = Freeze("#01000000");
    private static readonly SolidColorBrush HoverStroke = Freeze("#66A081FF");
    private static readonly SolidColorBrush SelectedStroke = Freeze("#A081FF");
    private static readonly SolidColorBrush SelectedFill = Freeze("#2D845EF7");
    private static readonly SolidColorBrush PressedStroke = Freeze("#4ADE80");
    private static readonly SolidColorBrush PressedFill = Freeze("#5522D38A");
    private static readonly SolidColorBrush RemappedStroke = Freeze("#F5B02B");
    private static readonly SolidColorBrush RemappedFill = Freeze("#30F5B02B");
    private static readonly SolidColorBrush AuxNormalFill = Freeze("#17162A");
    private static readonly SolidColorBrush AuxNormalBorder = Freeze("#35315A");
    private static readonly SolidColorBrush StickRingStroke = Freeze("#B28DFF");
    private static readonly SolidColorBrush CalloutBg = Freeze("#E616132B");
    private static readonly SolidColorBrush WhiteBrush = Freeze("#FFFFFF");
    private static readonly DropShadowEffect PressedEffect = FreezeEffect(Color.FromRgb(0x22, 0xD3, 0x8A), 26, 0.8);
    private static readonly DropShadowEffect SelectedEffect = FreezeEffect(Color.FromRgb(0xA0, 0x81, 0xFF), 30, 0.85);

    private readonly Dictionary<LogicalInput, Ellipse> _zoneEllipses = [];
    private readonly Dictionary<LogicalInput, TextBlock> _blankLabels = [];
    private readonly Dictionary<LogicalInput, Border> _auxZones;
    private Ellipse? _leftStickIndicator;
    private Ellipse? _rightStickIndicator;
    private TranslateTransform? _leftStickTransform;
    private TranslateTransform? _rightStickTransform;
    private Line? _calloutLine;
    private Border? _calloutPill;
    private TextBlock? _calloutLabel;
    private IReadOnlyList<ControllerHitZone> _currentZones = [];

    public ControllerArtworkControl()
    {
        InitializeComponent();

        _auxZones = new Dictionary<LogicalInput, Border>
        {
            [LogicalInput.LeftTrigger] = ZoneLT,
            [LogicalInput.RightTrigger] = ZoneRT,
            [LogicalInput.LeftShoulder] = ZoneLB,
            [LogicalInput.RightShoulder] = ZoneRB,
            [LogicalInput.Back] = ZoneBack,
            [LogicalInput.Start] = ZoneStart
        };

        RebuildArtworkAndOverlays();
        UpdateVisualStates();
    }

    public ControllerLayoutId LayoutId
    {
        get => (ControllerLayoutId)GetValue(LayoutIdProperty);
        set => SetValue(LayoutIdProperty, value);
    }

    public GamepadState LiveState
    {
        get => (GamepadState)GetValue(LiveStateProperty);
        set => SetValue(LiveStateProperty, value);
    }

    public LogicalInput? SelectedInput
    {
        get => (LogicalInput?)GetValue(SelectedInputProperty);
        set => SetValue(SelectedInputProperty, value);
    }

    public IReadOnlySet<LogicalInput>? RemappedInputs
    {
        get => (IReadOnlySet<LogicalInput>?)GetValue(RemappedInputsProperty);
        set => SetValue(RemappedInputsProperty, value);
    }

    public string? CalloutText
    {
        get => (string?)GetValue(CalloutTextProperty);
        set => SetValue(CalloutTextProperty, value);
    }

    public bool IsInteractive
    {
        get => (bool)GetValue(IsInteractiveProperty);
        set => SetValue(IsInteractiveProperty, value);
    }

    public bool ShowAuxBar
    {
        get => (bool)GetValue(ShowAuxBarProperty);
        set => SetValue(ShowAuxBarProperty, value);
    }

    public bool ShowCallout
    {
        get => (bool)GetValue(ShowCalloutProperty);
        set => SetValue(ShowCalloutProperty, value);
    }

    public ICommand? SelectInputCommand
    {
        get => (ICommand?)GetValue(SelectInputCommandProperty);
        set => SetValue(SelectInputCommandProperty, value);
    }

    private static void OnArtworkOrStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ControllerArtworkControl control)
        {
            control.RebuildArtworkAndOverlays();
            control.UpdateVisualStates();
        }
    }

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ControllerArtworkControl control)
        {
            control.UpdateVisualStates();
        }
    }

    private void RebuildArtworkAndOverlays()
    {
        var artwork = ControllerArtworkCatalog.Get(LayoutId);
        ArtworkImage.Source = ControllerArtworkCatalog.LoadBitmap(artwork.PackUri);
        ShoulderBar.Visibility = ShowAuxBar ? Visibility.Visible : Visibility.Collapsed;

        LabelLT.Text = ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.LeftTrigger, LayoutId);
        LabelRT.Text = ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.RightTrigger, LayoutId);
        LabelLB.Text = ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.LeftShoulder, LayoutId);
        LabelRB.Text = ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.RightShoulder, LayoutId);
        LabelBack.Text = ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.Back, LayoutId);
        LabelStart.Text = ControllerLayoutCatalog.GetDisplayLabel(LogicalInput.Start, LayoutId);

        OverlayCanvas.Children.Clear();
        _zoneEllipses.Clear();
        _blankLabels.Clear();
        _currentZones = ControllerArtworkCatalog.GetHitZones(LayoutId);

        foreach (var zone in _currentZones)
        {
            var diameter = zone.Radius * 2;
            var ellipse = new Ellipse
            {
                Width = diameter,
                Height = diameter,
                Fill = TransparentBrush,
                Stroke = TransparentBrush,
                StrokeThickness = 6,
                Cursor = IsInteractive ? Cursors.Hand : Cursors.Arrow,
                Tag = zone.Input,
                IsHitTestVisible = IsInteractive
            };

            if (IsInteractive)
            {
                ellipse.MouseLeftButtonDown += OnOverlayClick;
                ellipse.MouseEnter += (_, _) =>
                {
                    if (SelectedInput != zone.Input && !IsInputPressed(zone.Input, LiveState))
                    {
                        ellipse.Stroke = HoverStroke;
                        ellipse.StrokeThickness = 5;
                    }
                };
                ellipse.MouseLeave += (_, _) => UpdateVisualStates();
            }

            Canvas.SetLeft(ellipse, zone.CenterX - zone.Radius);
            Canvas.SetTop(ellipse, zone.CenterY - zone.Radius);
            OverlayCanvas.Children.Add(ellipse);
            _zoneEllipses[zone.Input] = ellipse;

            if (artwork.IsBlankFaceButtons && zone.Input is LogicalInput.A or LogicalInput.B or LogicalInput.X or LogicalInput.Y)
            {
                var label = new TextBlock
                {
                    Text = ControllerLayoutCatalog.GetDisplayLabel(zone.Input, LayoutId),
                    FontSize = 34,
                    FontWeight = FontWeights.Bold,
                    Foreground = WhiteBrush,
                    IsHitTestVisible = false,
                    TextAlignment = TextAlignment.Center,
                    Width = diameter
                };
                Canvas.SetLeft(label, zone.CenterX - zone.Radius);
                Canvas.SetTop(label, zone.CenterY - 24);
                OverlayCanvas.Children.Add(label);
                _blankLabels[zone.Input] = label;
            }

            if (zone.Input == LogicalInput.LeftThumb)
            {
                _leftStickTransform = new TranslateTransform();
                _leftStickIndicator = CreateStickIndicator(zone.CenterX, zone.CenterY, _leftStickTransform);
                OverlayCanvas.Children.Add(_leftStickIndicator);
            }
            else if (zone.Input == LogicalInput.RightThumb)
            {
                _rightStickTransform = new TranslateTransform();
                _rightStickIndicator = CreateStickIndicator(zone.CenterX, zone.CenterY, _rightStickTransform);
                OverlayCanvas.Children.Add(_rightStickIndicator);
            }
        }

        _calloutLine = new Line
        {
            Stroke = SelectedStroke,
            StrokeThickness = 5,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        OverlayCanvas.Children.Add(_calloutLine);

        _calloutLabel = new TextBlock
        {
            Foreground = WhiteBrush,
            FontSize = 32,
            FontWeight = FontWeights.SemiBold
        };
        _calloutPill = new Border
        {
            Background = CalloutBg,
            BorderBrush = SelectedStroke,
            BorderThickness = new Thickness(4),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(24, 10, 24, 10),
            Child = _calloutLabel,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = Color.FromRgb(0x84, 0x5E, 0xF7), BlurRadius = 28, ShadowDepth = 0, Opacity = 0.65 }
        };
        OverlayCanvas.Children.Add(_calloutPill);
    }

    private void UpdateVisualStates()
    {
        var state = LiveState;
        var selected = SelectedInput;
        var remapped = RemappedInputs;

        FillLT.Width = (state.Triggers.Left / 255.0) * 70.0;
        FillRT.Width = (state.Triggers.Right / 255.0) * 70.0;

        if (_leftStickTransform is not null)
        {
            _leftStickTransform.X = (state.Thumbsticks.LeftX / 32767.0) * 58.0;
            _leftStickTransform.Y = -(state.Thumbsticks.LeftY / 32767.0) * 58.0;
        }

        if (_rightStickTransform is not null)
        {
            _rightStickTransform.X = (state.Thumbsticks.RightX / 32767.0) * 58.0;
            _rightStickTransform.Y = -(state.Thumbsticks.RightY / 32767.0) * 58.0;
        }

        foreach (var pair in _zoneEllipses)
        {
            var input = pair.Key;
            var el = pair.Value;
            var isPressed = IsInputPressed(input, state);
            var isSelected = IsInteractive && selected == input;
            var isRemapped = remapped?.Contains(input) == true;

            if (isPressed)
            {
                el.Fill = PressedFill;
                el.Stroke = PressedStroke;
                el.StrokeThickness = isSelected ? 9 : 7;
                el.Effect = PressedEffect;
            }
            else if (isSelected)
            {
                el.Fill = SelectedFill;
                el.Stroke = SelectedStroke;
                el.StrokeThickness = 8;
                el.Effect = SelectedEffect;
            }
            else if (isRemapped)
            {
                el.Fill = RemappedFill;
                el.Stroke = RemappedStroke;
                el.StrokeThickness = 6;
                el.Effect = null;
            }
            else
            {
                el.Fill = TransparentBrush;
                el.Stroke = TransparentBrush;
                el.StrokeThickness = 0;
                el.Effect = null;
            }
        }

        foreach (var pair in _auxZones)
        {
            var input = pair.Key;
            var border = pair.Value;
            var isPressed = IsInputPressed(input, state);
            var isSelected = IsInteractive && selected == input;
            var isRemapped = remapped?.Contains(input) == true;

            if (isPressed)
            {
                border.Background = PressedFill;
                border.BorderBrush = PressedStroke;
                border.BorderThickness = new Thickness(2);
            }
            else if (isSelected)
            {
                border.Background = SelectedFill;
                border.BorderBrush = SelectedStroke;
                border.BorderThickness = new Thickness(2.2);
            }
            else if (isRemapped)
            {
                border.Background = RemappedFill;
                border.BorderBrush = RemappedStroke;
                border.BorderThickness = new Thickness(1.8);
            }
            else
            {
                border.Background = AuxNormalFill;
                border.BorderBrush = AuxNormalBorder;
                border.BorderThickness = new Thickness(1.4);
            }
        }

        UpdateCallout(selected);
    }

    private void UpdateCallout(LogicalInput? selected)
    {
        if (_calloutLine is null || _calloutPill is null || _calloutLabel is null)
        {
            return;
        }

        if (!ShowCallout || !IsInteractive || selected is null || string.IsNullOrWhiteSpace(CalloutText))
        {
            _calloutLine.Visibility = Visibility.Collapsed;
            _calloutPill.Visibility = Visibility.Collapsed;
            return;
        }

        var zone = _currentZones.FirstOrDefault(z => z.Input == selected.Value);
        if (zone is null)
        {
            _calloutLine.Visibility = Visibility.Collapsed;
            _calloutPill.Visibility = Visibility.Collapsed;
            return;
        }

        var rightSide = zone.CenterX >= 768;
        var pillX = rightSide ? Math.Min(zone.CenterX + 36, 1210) : Math.Max(zone.CenterX - 300, 36);
        var pillY = zone.CenterY > 360 ? Math.Max(zone.CenterY - 330, 26) : Math.Max(zone.CenterY - 200, 20);

        if (zone.Input is LogicalInput.A or LogicalInput.B or LogicalInput.X or LogicalInput.Y)
        {
            pillY = 58;
            pillX = rightSide ? 1130 : 120;
        }

        _calloutLabel.Text = CalloutText;
        Canvas.SetLeft(_calloutPill, pillX);
        Canvas.SetTop(_calloutPill, pillY);

        _calloutLine.X1 = zone.CenterX;
        _calloutLine.Y1 = zone.CenterY - zone.Radius;
        _calloutLine.X2 = pillX + 95;
        _calloutLine.Y2 = pillY + 62;

        _calloutLine.Visibility = Visibility.Visible;
        _calloutPill.Visibility = Visibility.Visible;
    }

    private void OnOverlayClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement el && el.Tag is LogicalInput input)
        {
            NotifySelected(input);
            e.Handled = true;
        }
    }

    private void OnAuxClick(object sender, MouseButtonEventArgs e)
    {
        if (!IsInteractive)
        {
            return;
        }

        if (sender is FrameworkElement el && el.Tag is string tag && Enum.TryParse<LogicalInput>(tag, out var input))
        {
            NotifySelected(input);
            e.Handled = true;
        }
    }

    private void NotifySelected(LogicalInput input)
    {
        SelectedInput = input;
        if (SelectInputCommand?.CanExecute(input) == true)
        {
            SelectInputCommand.Execute(input);
        }
    }

    private static Ellipse CreateStickIndicator(double centerX, double centerY, TranslateTransform transform)
    {
        var el = new Ellipse
        {
            Width = 54,
            Height = 54,
            Fill = Freeze("#2E845EF7"),
            Stroke = StickRingStroke,
            StrokeThickness = 5,
            IsHitTestVisible = false,
            RenderTransform = transform
        };
        Canvas.SetLeft(el, centerX - 27);
        Canvas.SetTop(el, centerY - 27);
        return el;
    }

    private static bool IsInputPressed(LogicalInput input, GamepadState state) =>
        input switch
        {
            LogicalInput.LeftTrigger => state.Triggers.Left > 15,
            LogicalInput.RightTrigger => state.Triggers.Right > 15,
            _ => (state.Buttons & ControllerLayoutCatalog.ToGamepadButton(input)) != 0
        };

    private static SolidColorBrush Freeze(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    private static DropShadowEffect FreezeEffect(Color color, double blurRadius, double opacity)
    {
        var effect = new DropShadowEffect
        {
            Color = color,
            BlurRadius = blurRadius,
            ShadowDepth = 0,
            Opacity = opacity
        };
        effect.Freeze();
        return effect;
    }
}

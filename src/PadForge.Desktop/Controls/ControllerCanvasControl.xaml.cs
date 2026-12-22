using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PadForge.Domain;

namespace PadForge.Desktop.Controls;

public partial class ControllerCanvasControl : UserControl
{
    public static readonly DependencyProperty LayoutIdProperty =
        DependencyProperty.Register(nameof(LayoutId), typeof(ControllerLayoutId), typeof(ControllerCanvasControl),
            new PropertyMetadata(ControllerLayoutId.Xbox360, OnVisualChanged));

    public static readonly DependencyProperty LiveStateProperty =
        DependencyProperty.Register(nameof(LiveState), typeof(GamepadState), typeof(ControllerCanvasControl),
            new PropertyMetadata(GamepadState.Neutral, OnVisualChanged));

    public static readonly DependencyProperty SelectedInputProperty =
        DependencyProperty.Register(nameof(SelectedInput), typeof(LogicalInput?), typeof(ControllerCanvasControl),
            new PropertyMetadata(null, OnVisualChanged));

    public static readonly DependencyProperty RemappedInputsProperty =
        DependencyProperty.Register(nameof(RemappedInputs), typeof(IReadOnlySet<LogicalInput>), typeof(ControllerCanvasControl),
            new PropertyMetadata(null, OnVisualChanged));

    public static readonly DependencyProperty SelectInputCommandProperty =
        DependencyProperty.Register(nameof(SelectInputCommand), typeof(ICommand), typeof(ControllerCanvasControl),
            new PropertyMetadata(null));

    private static readonly SolidColorBrush NormalFill = FreezeBrush("#202737");
    private static readonly SolidColorBrush NormalBorder = FreezeBrush("#38435C");
    private static readonly SolidColorBrush PressedFill = FreezeBrush("#22C55E");
    private static readonly SolidColorBrush PressedBorder = FreezeBrush("#86EFAC");
    private static readonly SolidColorBrush SelectedBorder = FreezeBrush("#9377FF");
    private static readonly SolidColorBrush RemappedBorder = FreezeBrush("#F59E0B");
    private static readonly SolidColorBrush RemappedFill = FreezeBrush("#352710");

    private readonly Dictionary<LogicalInput, Border> _zones;

    public ControllerCanvasControl()
    {
        InitializeComponent();

        _zones = new Dictionary<LogicalInput, Border>
        {
            [LogicalInput.A] = ZoneA,
            [LogicalInput.B] = ZoneB,
            [LogicalInput.X] = ZoneX,
            [LogicalInput.Y] = ZoneY,
            [LogicalInput.LeftShoulder] = ZoneLB,
            [LogicalInput.RightShoulder] = ZoneRB,
            [LogicalInput.LeftTrigger] = ZoneLT,
            [LogicalInput.RightTrigger] = ZoneRT,
            [LogicalInput.LeftThumb] = ZoneLS,
            [LogicalInput.RightThumb] = ZoneRS,
            [LogicalInput.DPadUp] = ZoneDPadUp,
            [LogicalInput.DPadDown] = ZoneDPadDown,
            [LogicalInput.DPadLeft] = ZoneDPadLeft,
            [LogicalInput.DPadRight] = ZoneDPadRight,
            [LogicalInput.Back] = ZoneBack,
            [LogicalInput.Start] = ZoneStart
        };

        ApplyTemplateGeometry();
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

    public ICommand? SelectInputCommand
    {
        get => (ICommand?)GetValue(SelectInputCommandProperty);
        set => SetValue(SelectInputCommandProperty, value);
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ControllerCanvasControl control)
        {
            if (e.Property == LayoutIdProperty)
            {
                control.ApplyTemplateGeometry();
            }

            control.UpdateVisualStates();
        }
    }

    private void OnZoneClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element
            && element.Tag is string tag
            && Enum.TryParse<LogicalInput>(tag, out var input))
        {
            SelectedInput = input;
            if (SelectInputCommand?.CanExecute(input) == true)
            {
                SelectInputCommand.Execute(input);
            }

            e.Handled = true;
        }
    }

    private void ApplyTemplateGeometry()
    {
        var template = ControllerLayoutCatalog.ResolveRenderTemplate(LayoutId);

        XboxBody.Visibility = template == ControllerLayoutId.Xbox360 ? Visibility.Visible : Visibility.Collapsed;
        Ds4Body.Visibility = template == ControllerLayoutId.DualShock4 ? Visibility.Visible : Visibility.Collapsed;
        Ds4Touchpad.Visibility = template == ControllerLayoutId.DualShock4 ? Visibility.Visible : Visibility.Collapsed;
        GenericBody.Visibility = template == ControllerLayoutId.Generic ? Visibility.Visible : Visibility.Collapsed;

        if (template == ControllerLayoutId.DualShock4)
        {
            Canvas.SetLeft(LeftStickHost, 200);
            Canvas.SetTop(LeftStickHost, 210);
            Canvas.SetLeft(DPadHost, 128);
            Canvas.SetTop(DPadHost, 152);
            Canvas.SetLeft(RightStickHost, 364);
            Canvas.SetTop(RightStickHost, 210);
            Canvas.SetLeft(ZoneBack, 214);
            Canvas.SetTop(ZoneBack, 120);
            Canvas.SetLeft(ZoneStart, 384);
            Canvas.SetTop(ZoneStart, 120);
            GuideRing.Visibility = Visibility.Visible;
            GuideInner.Visibility = Visibility.Visible;
            Canvas.SetLeft(GuideRing, 297);
            Canvas.SetTop(GuideRing, 222);
            Canvas.SetLeft(GuideInner, 307);
            Canvas.SetTop(GuideInner, 232);

            LabelA.Text = "×";
            LabelB.Text = "○";
            LabelX.Text = "□";
            LabelY.Text = "△";
            LabelLB.Text = "L1";
            LabelRB.Text = "R1";
            LabelLT.Text = "L2";
            LabelRT.Text = "R2";
            LabelLS.Text = "L3";
            LabelRS.Text = "R3";
            LabelBack.Text = "Shr";
            LabelStart.Text = "Opt";
        }
        else if (template == ControllerLayoutId.Generic)
        {
            Canvas.SetLeft(LeftStickHost, 198);
            Canvas.SetTop(LeftStickHost, 210);
            Canvas.SetLeft(DPadHost, 126);
            Canvas.SetTop(DPadHost, 148);
            Canvas.SetLeft(RightStickHost, 366);
            Canvas.SetTop(RightStickHost, 210);
            Canvas.SetLeft(ZoneBack, 238);
            Canvas.SetTop(ZoneBack, 152);
            Canvas.SetLeft(ZoneStart, 360);
            Canvas.SetTop(ZoneStart, 152);
            GuideRing.Visibility = Visibility.Collapsed;
            GuideInner.Visibility = Visibility.Collapsed;

            LabelA.Text = "B1";
            LabelB.Text = "B2";
            LabelX.Text = "B3";
            LabelY.Text = "B4";
            LabelLB.Text = "LB";
            LabelRB.Text = "RB";
            LabelLT.Text = "LT";
            LabelRT.Text = "RT";
            LabelLS.Text = "LS";
            LabelRS.Text = "RS";
            LabelBack.Text = "Sel";
            LabelStart.Text = "Sta";
        }
        else
        {
            Canvas.SetLeft(LeftStickHost, 138);
            Canvas.SetTop(LeftStickHost, 148);
            Canvas.SetLeft(DPadHost, 206);
            Canvas.SetTop(DPadHost, 210);
            Canvas.SetLeft(RightStickHost, 364);
            Canvas.SetTop(RightStickHost, 210);
            Canvas.SetLeft(ZoneBack, 238);
            Canvas.SetTop(ZoneBack, 140);
            Canvas.SetLeft(ZoneStart, 360);
            Canvas.SetTop(ZoneStart, 140);
            GuideRing.Visibility = Visibility.Visible;
            GuideInner.Visibility = Visibility.Visible;
            Canvas.SetLeft(GuideRing, 297);
            Canvas.SetTop(GuideRing, 126);
            Canvas.SetLeft(GuideInner, 307);
            Canvas.SetTop(GuideInner, 136);

            LabelA.Text = "A";
            LabelB.Text = "B";
            LabelX.Text = "X";
            LabelY.Text = "Y";
            LabelLB.Text = "LB";
            LabelRB.Text = "RB";
            LabelLT.Text = "LT";
            LabelRT.Text = "RT";
            LabelLS.Text = "LS";
            LabelRS.Text = "RS";
            LabelBack.Text = "Back";
            LabelStart.Text = "Start";
        }
    }

    private void UpdateVisualStates()
    {
        var state = LiveState;
        var selected = SelectedInput;
        var remapped = RemappedInputs;

        FillLT.Width = (state.Triggers.Left / 255.0) * 82.0;
        FillRT.Width = (state.Triggers.Right / 255.0) * 82.0;

        LeftStickOffset.X = (state.Thumbsticks.LeftX / 32767.0) * 14.0;
        LeftStickOffset.Y = -(state.Thumbsticks.LeftY / 32767.0) * 14.0;
        RightStickOffset.X = (state.Thumbsticks.RightX / 32767.0) * 14.0;
        RightStickOffset.Y = -(state.Thumbsticks.RightY / 32767.0) * 14.0;

        foreach (var pair in _zones)
        {
            var input = pair.Key;
            var border = pair.Value;
            var isPressed = IsInputPressed(input, state);
            var isSelected = selected == input;
            var isRemapped = remapped?.Contains(input) == true;

            if (isPressed)
            {
                border.Background = PressedFill;
                border.BorderBrush = PressedBorder;
                border.BorderThickness = new Thickness(isSelected ? 3 : 2);
            }
            else if (isSelected)
            {
                border.Background = isRemapped ? RemappedFill : NormalFill;
                border.BorderBrush = SelectedBorder;
                border.BorderThickness = new Thickness(3);
            }
            else if (isRemapped)
            {
                border.Background = RemappedFill;
                border.BorderBrush = RemappedBorder;
                border.BorderThickness = new Thickness(2.2);
            }
            else
            {
                border.Background = NormalFill;
                border.BorderBrush = NormalBorder;
                border.BorderThickness = new Thickness(1.8);
            }
        }
    }

    private static bool IsInputPressed(LogicalInput input, GamepadState state) =>
        input switch
        {
            LogicalInput.LeftTrigger => state.Triggers.Left > 15,
            LogicalInput.RightTrigger => state.Triggers.Right > 15,
            _ => (state.Buttons & ControllerLayoutCatalog.ToGamepadButton(input)) != 0
        };

    private static SolidColorBrush FreezeBrush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}

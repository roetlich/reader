using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Pace.Core;

namespace Pace.Views;

public partial class SpeedControl : UserControl
{
    private readonly ScaleTransform _leftFill = new(0, 1);
    private readonly ScaleTransform _rightFill = new(0, 1);
    private IPointer? _drag;
    public event Action<int>? SpeedChanged;

    public bool Analog
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            SpeedReadout.IsVisible = !value;
            AnalogReadout.IsVisible = value;
            ShowSpeed();
        }
    }

    public bool Adaptive
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            SpeedUnit.Text = value ? "WPM average" : "WPM";
            AutomationProperties.SetName(SpeedSlider, value ? "Average words per minute" : "Words per minute");
        }
    } = true;

    public int Speed
    {
        get => (int)Math.Round(SpeedSlider.Value);
        set => SpeedSlider.Value = value;
    }

    public SpeedControl()
    {
        InitializeComponent();
        LeftMeter.RenderTransform = _leftFill;
        RightMeter.RenderTransform = _rightFill;
        SpeedSlider.Maximum = ReaderSettings.MaxSpeed;
        SpeedSlider.Minimum = ReaderSettings.MinSpeed;
        SpeedSlider.SmallChange = SpeedSlider.LargeChange = SpeedSlider.TickFrequency = ReaderSettings.SpeedStep;
        // Preview every tick, but persist one value per drag. The slider's thumb
        // or track can capture the pointer and handle the release itself.
        SpeedSlider.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(SpeedSlider).Properties.IsLeftButtonPressed) _drag = e.Pointer;
        }, RoutingStrategies.Tunnel);
        SpeedSlider.AddHandler(PointerReleasedEvent, (_, e) => EndDrag(e.Pointer), RoutingStrategies.Tunnel);
        SpeedSlider.PointerCaptureLost += (_, e) => EndDrag(e.Pointer);
        SpeedSlider.ValueChanged += (_, _) =>
        {
            ShowSpeed();
            if (_drag is null) SpeedChanged?.Invoke(Speed);
        };
        ShowSpeed();
    }

    private void EndDrag(IPointer pointer)
    {
        if (_drag != pointer) return;
        _drag = null;
        SpeedChanged?.Invoke(Speed);
    }

    private void ShowSpeed()
    {
        var speed = Speed;
        if (Analog) ShowDrag(null);
        else ValueText.Text = speed.ToString();
        Slower.IsEnabled = speed > SpeedSlider.Minimum;
        Faster.IsEnabled = speed < SpeedSlider.Maximum;
    }

    public void ShowDrag(DragPace? pace)
    {
        if (!Analog) return;
        var speed = Speed;
        var min = SpeedSlider.Minimum;
        var (label, level) = pace switch
        {
            { Reverse: true } p => ("Rewinding", -double.Lerp(DragPace.RewindThreshold, 1,
                (p.WordsPerMinute - min) / (DragPace.MaxRewindSpeed - min))),
            { } p when p.WordsPerMinute < speed => ("Slower",
                -DragPace.RewindThreshold * Math.Sqrt((speed - p.WordsPerMinute) / (speed - min))),
            { } p when p.WordsPerMinute > speed => ("Faster",
                Math.Sqrt((p.WordsPerMinute - speed) / (SpeedSlider.Maximum - speed))),
            _ => ("Base pace", 0d)
        };
        if (PaceLabel.Text != label) PaceLabel.Text = label;
        FillMeter(_leftFill, -level);
        FillMeter(_rightFill, level);
    }

    private static void FillMeter(ScaleTransform fill, double level)
    {
        // Each side is at most 48 pixels. Scale in place only when the fill
        // visibly changes, without measuring the reading area on each move.
        var scale = Math.Round(Math.Clamp(level, 0, 1) * 48) / 48;
        if (fill.ScaleX != scale) fill.ScaleX = scale;
    }

    private void Decrease(object? sender, RoutedEventArgs e) => Speed -= ReaderSettings.SpeedStep;
    private void Increase(object? sender, RoutedEventArgs e) => Speed += ReaderSettings.SpeedStep;
}

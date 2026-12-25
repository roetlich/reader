using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Pace.Core;

namespace Pace.Views;

public partial class SpeedControl : UserControl
{
    private IPointer? _drag;
    public event Action<int>? SpeedChanged;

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
        ValueText.Text = Speed.ToString();
        Slower.IsEnabled = Speed > SpeedSlider.Minimum;
        Faster.IsEnabled = Speed < SpeedSlider.Maximum;
    }

    private void Decrease(object? sender, RoutedEventArgs e) => Speed -= ReaderSettings.SpeedStep;
    private void Increase(object? sender, RoutedEventArgs e) => Speed += ReaderSettings.SpeedStep;
}

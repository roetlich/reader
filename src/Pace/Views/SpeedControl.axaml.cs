using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Pace.Core;

namespace Pace.Views;

public partial class SpeedControl : UserControl
{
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
        SpeedSlider.ValueChanged += (_, _) =>
        {
            ShowSpeed();
            SpeedChanged?.Invoke(Speed);
        };
        ShowSpeed();
    }

    private void ShowSpeed()
    {
        ValueText.Text = Speed.ToString();
        Slower.IsEnabled = Speed > SpeedSlider.Minimum;
        Faster.IsEnabled = Speed < SpeedSlider.Maximum;
    }

    private void Decrease(object? sender, RoutedEventArgs e) => Speed -= 10;
    private void Increase(object? sender, RoutedEventArgs e) => Speed += 10;
}

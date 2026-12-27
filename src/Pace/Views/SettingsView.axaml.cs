using Avalonia.Controls;
using Avalonia.Interactivity;
using Pace.Core;

namespace Pace.Views;

public partial class SettingsView : UserControl
{
    public event Action<ReaderSettings>? Saved;

    public SettingsView()
    {
        InitializeComponent();
        Preview.Show("river");
        foreach (var slider in new[] { WordSize, SentenceSize })
        {
            slider.Maximum = ReaderSettings.MaxScale;
            slider.Minimum = ReaderSettings.MinScale;
            slider.ValueChanged += (_, _) => UpdatePreview();
        }
        FontPicker.SelectionChanged += (_, _) => UpdatePreview();
        DarkSwitch.IsCheckedChanged += (_, _) => UpdatePreview();
        SpacingSwitch.IsCheckedChanged += (_, _) => UpdatePreview();
        HighlightSwitch.IsCheckedChanged += (_, _) => UpdatePreview();
        TimingSwitch.IsCheckedChanged += (_, _) => DefaultSpeed.Adaptive = TimingSwitch.IsChecked == true;
        AnalogSwitch.IsCheckedChanged += (_, _) => DefaultSpeed.Analog = AnalogSwitch.IsChecked == true;
    }

    public void Configure(bool mobileLayout)
    {
        LandscapeSetting.IsVisible = mobileLayout;
        WordSize.Maximum = mobileLayout ? ReaderSettings.MaxScale : ReaderSettings.MaxDesktopWordScale;
        Preview.BaseFontSize = mobileLayout ? 37 : 29;
        // Reserve the maximum once so adjusting zoom never moves the slider under a finger.
        PreviewSlot.Height = mobileLayout ? 110 : 136;
    }

    private void SwitchTab(object? sender, RoutedEventArgs e) => SelectTab(sender == AppearanceButton);

    private void SelectTab(bool appearance)
    {
        AppearancePanel.IsVisible = appearance;
        ReadingPanel.IsVisible = !appearance;
        ReadingButton.Classes.Set("selected", !appearance);
        AppearanceButton.Classes.Set("selected", appearance);
        SettingsScroll.ScrollToHome();
        if (appearance) UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (!AppearancePanel.IsVisible) return;
        var appearance = new ReadingStyle((ReaderFont)FontPicker.SelectedIndex, (int)WordSize.Value,
            HighlightSwitch.IsChecked == true, SpacingSwitch.IsChecked == true, DarkSwitch.IsChecked == true);
        Preview.Typography = appearance;
        var top = Preview.FitGuides(0, PreviewSlot.Height, WordSize.Maximum, preferredBaseline: PreviewSlot.Height / 2);
        Preview.Margin = new(0, top, 0, 0);
        PreviewPaper.Background = appearance.Colors.Paper;
        SentencePreview.Foreground = appearance.Colors.For(TokenKind.Text);
        SentencePreview.FontFamily = appearance.Family;
        SentencePreview.FontSize = 16 * SentenceSize.Value / 100;
        SentencePreview.LetterSpacing = appearance.Tracking(SentencePreview.FontSize);
        WordPercent.Text = $"{WordSize.Value:0}%";
        SentencePercent.Text = $"{SentenceSize.Value:0}%";
    }

    public void Load(ReaderSettings settings, bool motionAvailable)
    {
        SelectTab(false);
        DefaultSpeed.Speed = settings.WordsPerMinute;
        DefaultSpeed.Adaptive = settings.AdaptiveTiming;
        SeamlessSwitch.IsChecked = settings.SeamlessReading;
        AnalogSwitch.IsChecked = settings.AnalogSpeed;
        HoldSwitch.IsChecked = settings.HoldToRead;
        TimingSwitch.IsChecked = settings.AdaptiveTiming;
        ShortPhrasesSwitch.IsChecked = settings.ShortPhrases;
        HighlightSwitch.IsChecked = settings.HighlightFocus;
        DefinitionsSwitch.IsChecked = settings.Definitions;
        SidePicker.SelectedIndex = (int)settings.LandscapeControls;
        MotionSwitch.IsEnabled = motionAvailable;
        MotionHint.Text = motionAvailable ? "Colored dots at the edges follow movement while reading."
            : "No accessible motion sensor detected.";
        MotionSwitch.IsChecked = settings.MotionCues;
        FontPicker.SelectedIndex = (int)settings.Font;
        WordSize.Value = settings.WordScale;
        SentenceSize.Value = settings.SentenceScale;
        DarkSwitch.IsChecked = settings.DarkTheme;
        SpacingSwitch.IsChecked = settings.WideSpacing;
    }

    private void Save(object? sender, RoutedEventArgs e) => Saved?.Invoke(new()
    {
        WordsPerMinute = DefaultSpeed.Speed,
        SeamlessReading = SeamlessSwitch.IsChecked == true,
        AnalogSpeed = AnalogSwitch.IsChecked == true,
        HoldToRead = HoldSwitch.IsChecked == true,
        AdaptiveTiming = TimingSwitch.IsChecked == true,
        ShortPhrases = ShortPhrasesSwitch.IsChecked == true,
        HighlightFocus = HighlightSwitch.IsChecked == true,
        Definitions = DefinitionsSwitch.IsChecked == true,
        MotionCues = MotionSwitch.IsChecked == true,
        Font = (ReaderFont)FontPicker.SelectedIndex,
        WordScale = (int)WordSize.Value,
        SentenceScale = (int)SentenceSize.Value,
        DarkTheme = DarkSwitch.IsChecked == true,
        WideSpacing = SpacingSwitch.IsChecked == true,
        LandscapeControls = (ControlSide)SidePicker.SelectedIndex
    });
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Pace.Core;

namespace Pace.Views;

public partial class ReaderView : UserControl
{
    private readonly DispatcherTimer _clock = new();
    private ReaderSettings _settings = new();
    private ReadingSession? _session;
    private Segment _shownFrame = new(-1, -1);
    private bool _showingPage;
    private readonly Action _beginDwell;
    public IMotionSource? Motion { get; set; }
    public bool MobileLayout { get; set; }

    public event Action<string>? ProgressChanged;
    public event Action<int>? SpeedChanged;

    public ReaderView()
    {
        InitializeComponent();
        ConnectInput();
        Speed.Speed = _settings.WordsPerMinute;
        Speed.Analog = _settings.AnalogSpeed;
        Passage.ApplySettings(_settings);
        UpdatePageHint();
        _beginDwell = BeginDwell;
        SizeChanged += (_, _) => Resize();
        Stage.SizeChanged += (_, _) => SizeWordBox();
        Track.SizeChanged += (_, _) => ShowProgress();
        _clock.Tick += (_, _) =>
        {
            _clock.Stop();
            if (!IsEffectivelyVisible || CurrentWord.Bounds.Width < 8)
            {
                Pause();
                return;
            }
            _session?.Advance(reverse: _dragPace?.Reverse == true);
            Refresh();
        };
        Speed.SpeedChanged += speed =>
        {
            if (speed != _settings.WordsPerMinute) SpeedChanged?.Invoke(speed);
        };
    }

    public void ApplySettings(ReaderSettings settings)
    {
        var speedOnly = _settings with { WordsPerMinute = settings.WordsPerMinute } == settings;
        var switchMode = _settings.SeamlessReading != settings.SeamlessReading;
        if (!speedOnly) Pause();
        _settings = settings;
        Speed.Speed = settings.WordsPerMinute;
        Speed.Adaptive = settings.AdaptiveTiming;
        Speed.Analog = settings.AnalogSpeed;
        if (speedOnly) return;
        if (switchMode)
        {
            ClearSentence();
            Passage.Load(settings.SeamlessReading ? _session?.Document : null);
        }
        Page.IsVisible = settings.SeamlessReading;
        Passage.ApplySettings(settings);
        UpdatePageHint();
        CurrentWord.Typography = new(settings);
        Resize();
        // Reflow anchors the line the reader is browsing, which can be far
        // from the highlighted playback position. Only a mode switch seeks it.
        if (switchMode) Refresh();
        else ShowPlayState();
    }

    public void Load(ReadingDocument? document)
    {
        Pause();
        CurrentWord.Clear();
        ClearSentence();
        _shownFrame = new(-1, -1);
        _session = document is null ? null : new(document);
        Passage.Load(_settings.SeamlessReading ? document : null);
        if (document is not null) Dots.NewDocument();
        Refresh();
    }

    private void UpdatePageHint()
    {
        PageHint.Text = _settings.AnalogSpeed ? "Hold a word to read · Slide to adjust pace" : "Hold a word to read · Release to return";
    }

    private void Resize()
    {
        var side = MobileLayout && Bounds is { Height: > 0 and < 445, Width: >= 480 and <= 1100 };
        Grid.SetRow(ControlsPanel, side ? 0 : 1);
        Grid.SetColumn(ControlsPanel, !side ? 1 : _settings.LandscapeControls == ControlSide.Left ? 0 : 2);
        ControlsPanel.Width = side ? 216 : double.NaN;
        ControlsPanel.VerticalAlignment = VerticalAlignment.Center;
        ControlsPanel.Margin = side ? new(8, 0) : new(14, 0, 14, Bounds.Height > 550 ? 28 : 14);
        ControlsPanel.Spacing = Bounds.Height < 440 ? 4 : 14;
        Playback.ColumnSpacing = side || Bounds.Width < 365 ? 4 : 14;
        PlayLabel.IsVisible = !side;
        PageHint.IsVisible = Bounds.Height > 355;
        PlayButton.FontSize = Bounds.Width < 355 ? 14 : 16;

        // Use the full reading column, including on tablets and wide desktop windows.
        CurrentWord.BaseFontSize = side ? 44 : Bounds.Height < 440 ? 37 : Bounds.Width < 600 ? 55 : 70;
        var inset = Math.Clamp(16 * (2 - _settings.WordScale / 100d), 4, 16);
        Stage.Margin = new(inset, 0);
        ContextArea.Margin = new(16 - inset, side || Bounds.Height < 500 ? 10 : 24, 16 - inset, 8);
        ContextText.FontFamily = CurrentWord.Typography.Family;
        ContextText.Foreground = CurrentWord.Typography.Colors.For(TokenKind.Text);
        ContextText.FontSize = (Bounds.Width < 600 || side ? 17 : 19) * _settings.SentenceScale / 100d;
        ContextText.LineHeight = ContextText.FontSize * (_settings.WideSpacing ? 1.8 : 1.55);
        ContextText.LetterSpacing = CurrentWord.Typography.Tracking(ContextText.FontSize);
        SizeWordBox();
        if (!_settings.SeamlessReading && _session is { Playing: false }) ShowSentence(reflow: true);
    }

    private void SizeWordBox()
    {
        // Use the actual space between progress and playback. Reserve a line of
        // context even when hidden so that pausing cannot move the baseline.
        var stageHeight = Stage.Bounds.Height;
        if (stageHeight <= 0) return;
        var bottom = stageHeight - ContextArea.Margin.Top - ContextArea.Margin.Bottom - Math.Ceiling(ContextText.LineHeight);
        var maxZoom = MobileLayout ? ReaderSettings.MaxScale : ReaderSettings.MaxDesktopWordScale;
        var top = CurrentWord.FitGuides(8, bottom, maxZoom, preferredBaseline: stageHeight / 2);
        Stage.RowDefinitions[0].Height = new GridLength(top);
        Dots.SetWordBand(top, top + CurrentWord.Height);

        // When the top margin is shallow, float the definition from the top rather than covering
        // the sentence (and the hovered word) at the bottom of the reading area.
        var compact = top < 144;
        Grid.SetRowSpan(DefinitionCard, compact ? 3 : 1);
        DefinitionCard.VerticalAlignment = compact ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        DefinitionCard.MaxHeight = compact ? Math.Max(112, Math.Floor(stageHeight * 0.36)) : 300;
    }

    private void TogglePlay(object? sender, RoutedEventArgs e)
    {
        if (!_settings.HoldToRead && _heldPointer is null) Toggle();
    }

    private void Toggle()
    {
        if (_session is { Playing: true })
        {
            _session.Pause();
            Refresh();
        }
        else Start();
    }

    private void Start()
    {
        if (_session is not { Playing: false }) return;
        _session.Play(_settings.ShortPhrases);
        Refresh();
    }

    public void Pause() => PauseAt(null);

    private void PauseAt(int? word)
    {
        _spaceHeld = false;
        CancelPress();
        if (_session is not { Playing: true })
        {
            DismissDefinition();
            return;
        }
        if (word.HasValue) _session.Seek(word.Value);
        else _session.Pause();
        Refresh();
    }

    private void Previous(object? sender, RoutedEventArgs e) => Jump(false);
    private void Next(object? sender, RoutedEventArgs e) => Jump(true);

    public void Jump(bool forward)
    {
        if (_session is null) return;
        CancelPress();
        _session.Pause();
        if (forward) _session.Next();
        else _session.Previous();
        Refresh();
    }

    private void Refresh()
    {
        _clock.Stop();
        DismissDefinition();
        Dots.Listen(_settings.MotionCues && _session is { Playing: true } ? Motion : null, CurrentWord.Typography.Colors);
        if (_session is null) return;
        var page = _settings.SeamlessReading && !_session.Playing;
        if (page != _showingPage)
        {
            _showingPage = page;
            // Keep the scroller laid out behind playback. Releasing a hold can
            // then reveal the exact same lines without rebuilding the page.
            Page.Opacity = page ? 1 : 0;
            Page.IsHitTestVisible = page;
            CurrentWord.IsVisible = !page;
        }
        // Playing can expand the selected word into a phrase at the same index.
        // Always request a fresh render acknowledgement, even for identical text.
        var frame = _session.Frame;
        var moved = frame.Start != _shownFrame.Start;
        var text = frame == _shownFrame ? CurrentWord.Word : _session.Document.TextOf(frame);
        if (frame.Count > 1) text = text.Replace('\n', ' ');
        _shownFrame = frame;
        CurrentWord.Show(text, _session.Current.Kind, _session.Playing ? _beginDwell : null);
        if (moved)
        {
            ShowProgress();
            PreviousButton.IsEnabled = _session.Index > 0;
            NextButton.IsEnabled = _session.CanGoNext;
        }
        ShowPlayState();
        ContextArea.IsVisible = !_settings.SeamlessReading && !_session.Playing;
        if (_session.Playing) return;
        if (_session.Finished) CancelPress();
        if (page) Passage.ShowPosition(_session.Index);
        else ShowSentence();
    }

    private void BeginDwell()
    {
        if (_session is not { Playing: true }) return;
        // A fresh one-shot dwell for each rendered frame. No catch-up or advancement on elapsed time alone.
        var delay = _session.Delay(_dragPace?.WordsPerMinute ?? Speed.Speed,
            _settings.AdaptiveTiming && _dragPace?.Reverse != true);
        _clock.Interval = TimeSpan.FromMilliseconds(Math.Ceiling(delay.TotalMilliseconds));
        _clock.Start();
    }

    private void ShowPlayState()
    {
        var playing = _session?.Playing == true;
        var finished = _session?.Finished == true;
        var label = playing ? (_settings.HoldToRead || _pauseOnRelease ? "Release to pause" : "Pause")
            : finished ? (_settings.HoldToRead ? "Hold to replay" : "Replay")
            : _settings.HoldToRead ? "Hold to read" : "Play";
        if (PlayLabel.Text == label) return;
        PlayLabel.Text = label;
        AutomationProperties.SetName(PlayButton, label);
        PlayGlyph.Data = (Geometry)Application.Current!.Resources[playing ? "PauseIcon" : "PlayIcon"]!;
    }

    private void ShowProgress()
    {
        if (_session is null) return;
        var count = _session.Document.Tokens.Count;
        Progress.Width = Track.Bounds.Width * (_session.Index + 1) / count;
        ProgressChanged?.Invoke($"{_session.Index + 1:N0} / {count:N0}");
    }
}

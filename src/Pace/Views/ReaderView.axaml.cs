using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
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
    private int _shownIndex = -1;
    private bool _spaceHeld;
    private IPointer? _heldPointer;
    private readonly Action _beginDwell;
    public IMotionSource? Motion { get; set; }
    public bool MobileLayout { get; set; }

    public event Action<string>? ProgressChanged;
    public event Action<int>? SpeedChanged;

    public ReaderView()
    {
        InitializeComponent();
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
            _session?.Advance();
            Refresh();
        };
        Speed.SpeedChanged += speed =>
        {
            if (speed != _settings.WordsPerMinute) SpeedChanged?.Invoke(speed);
        };
        PlayButton.AddHandler(PointerPressedEvent, PlayPressed, RoutingStrategies.Tunnel);
        PlayButton.AddHandler(PointerReleasedEvent, PlayReleased, RoutingStrategies.Tunnel);
        PlayButton.PointerCaptureLost += (_, e) => Release(e.Pointer);
    }

    public void ApplySettings(ReaderSettings settings)
    {
        var speedOnly = _settings with { WordsPerMinute = settings.WordsPerMinute } == settings;
        _settings = settings;
        Speed.Speed = settings.WordsPerMinute;
        Speed.Adaptive = settings.AdaptiveTiming;
        if (speedOnly) return;
        CurrentWord.Typography = new(settings);
        Resize();
        ShowPlayState();
    }

    public void Load(ReadingDocument? document)
    {
        Pause();
        CurrentWord.Clear();
        ClearSentence();
        _shownIndex = -1;
        _session = document is null ? null : new(document);
        if (document is not null) Dots.NewDocument();
        Refresh();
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
        if (_session is { Playing: false }) ShowSentence(reflow: true);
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

    public void SpaceDown()
    {
        if (_spaceHeld || _session is null) return;
        _spaceHeld = true;
        if (_settings.HoldToRead) Start();
        else Toggle();
    }

    public void SpaceUp()
    {
        if (!_spaceHeld) return;
        _spaceHeld = false;
        if (_settings.HoldToRead && _heldPointer is null) Pause();
    }

    private void PlayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_settings.HoldToRead || _heldPointer is not null || !e.GetCurrentPoint(PlayButton).Properties.IsLeftButtonPressed) return;
        _heldPointer = e.Pointer;
        e.Pointer.Capture(PlayButton);
        e.Handled = true;
        Start();
    }

    private void PlayReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != _heldPointer) return;
        Release(e.Pointer);
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void Release(IPointer pointer)
    {
        if (pointer != _heldPointer) return;
        _heldPointer = null;
        if (!_spaceHeld) Pause();
    }

    private void TogglePlay(object? sender, RoutedEventArgs e)
    {
        if (!_settings.HoldToRead) Toggle();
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
        _session.Play();
        Refresh();
    }

    public void Pause()
    {
        _spaceHeld = false;
        var pointer = _heldPointer;
        _heldPointer = null;
        pointer?.Capture(null);
        if (_session is not { Playing: true })
        {
            DismissDefinition();
            return;
        }
        _session.Pause();
        Refresh();
    }

    private void Previous(object? sender, RoutedEventArgs e) => Jump(false);
    private void Next(object? sender, RoutedEventArgs e) => Jump(true);

    public void Jump(bool forward)
    {
        if (_session is null) return;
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
        // Play/pause needs a fresh render acknowledgement even at the same index,
        // but neither the text nor the progress counter has changed in that case.
        var moved = _session.Index != _shownIndex;
        var text = moved ? _session.CurrentText.ToString() : CurrentWord.Word;
        CurrentWord.Show(text, _session.Current.Kind, _session.Playing ? _beginDwell : null);
        if (moved)
        {
            _shownIndex = _session.Index;
            ShowProgress();
            PreviousButton.IsEnabled = _session.Index > 0;
            NextButton.IsEnabled = _session.CanGoNext;
        }
        ShowPlayState();
        ContextArea.IsVisible = !_session.Playing;
        if (!_session.Playing) ShowSentence();
    }

    private void BeginDwell()
    {
        if (_session is not { Playing: true }) return;
        // A fresh one-shot dwell for each rendered word. No catch-up or advancement on elapsed time alone.
        var speed = Speed.Speed;
        var timing = speed == _settings.WordsPerMinute ? _settings : _settings with { WordsPerMinute = speed };
        _clock.Interval = TimeSpan.FromMilliseconds(Math.Ceiling(_session.Delay(timing).TotalMilliseconds));
        _clock.Start();
    }

    private void ShowPlayState()
    {
        var playing = _session?.Playing == true;
        var finished = _session?.Finished == true;
        var label = playing ? (_settings.HoldToRead ? "Release to pause" : "Pause")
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

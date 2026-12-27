using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Pace.Core;

namespace Pace.Views;

public partial class ReaderView
{
    private const double Slop = 8;
    private readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private IPointer? _candidate, _heldPointer;
    private int? _pressedWord;
    private Point _origin;
    private bool _spaceHeld, _pauseOnRelease;
    private DragPace? _dragPace;

    private void ConnectInput()
    {
        _hold.Tick += (_, _) => HoldWord();
        Passage.AddHandler(PointerPressedEvent, PassagePressed, RoutingStrategies.Tunnel);
        Passage.AddHandler(PointerWheelChangedEvent, (_, _) =>
        {
            CancelCandidate();
            DismissDefinition();
        }, RoutingStrategies.Tunnel);
        PlayButton.AddHandler(PointerPressedEvent, PlayPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, TrackPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, EndPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        PointerCaptureLost += (_, e) =>
        {
            if (_candidate == e.Pointer) CancelCandidate();
            if (_heldPointer == e.Pointer) EndHold();
        };
    }

    public void SpaceDown()
    {
        if (_spaceHeld || _session is null || _heldPointer is not null && !_settings.HoldToRead) return;
        CancelCandidate();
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

    private void PassagePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_showingPage || _heldPointer is not null || !e.GetCurrentPoint(Passage).Properties.IsLeftButtonPressed) return;
        CancelCandidate();
        DismissDefinition();
        if (Passage.HitWord(e.GetPosition(Passage)) is not { } index) return;
        // Leave implicit capture with the scroller until a hold or a deliberate
        // horizontal slide wins. A flick must never start playback or a lookup.
        _candidate = e.Pointer;
        _pressedWord = index;
        _origin = e.GetPosition(this);
        _hold.Start();
    }

    private void HoldWord()
    {
        if (_candidate is not { } pointer || _pressedWord is not { } index || _session is null ||
            !_showingPage || !IsEffectivelyVisible || !IsEffectivelyEnabled ||
            this.TranslatePoint(_origin, Passage) is not { } point || Passage.HitWord(point) != index)
        {
            CancelCandidate();
            return;
        }
        BeginHold(pointer, pauseOnRelease: true, index);
    }

    private void PlayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_heldPointer is not null || !e.GetCurrentPoint(PlayButton).Properties.IsLeftButtonPressed) return;
        CancelCandidate();
        _origin = e.GetPosition(this);
        if (!_settings.HoldToRead)
        {
            // Keep regular button clicks in toggle mode. A horizontal drag on
            // that same button adjusts playback without toggling it off.
            if (_settings.AnalogSpeed) _candidate = e.Pointer;
            return;
        }
        BeginHold(e.Pointer, pauseOnRelease: true);
        e.Handled = true;
    }

    private void BeginHold(IPointer pointer, bool pauseOnRelease, int? index = null)
    {
        CancelCandidate();
        // Capture the common ancestor: the page disappears under the pointer
        // and release can occur well outside the button or the original word.
        pointer.Capture(this);
        if (pointer.Captured != this) return;
        _heldPointer = pointer;
        _pauseOnRelease = pauseOnRelease;
        if (index is { } word) _session!.Seek(word);
        Start();
    }

    private void TrackPress(object? sender, PointerEventArgs e)
    {
        if (_candidate != e.Pointer && _heldPointer != e.Pointer) return;
        Vector delta = e.GetPosition(this) - _origin;
        if (_candidate == e.Pointer)
        {
            if (delta.Length <= Slop) return;
            if (!_settings.AnalogSpeed || Math.Abs(delta.X) <= Math.Abs(delta.Y) * 1.5)
            {
                CancelCandidate();
                return;
            }
            if (_pressedWord.HasValue) HoldWord();
            else BeginHold(e.Pointer, pauseOnRelease: false);
        }
        if (_heldPointer != e.Pointer) return;
        e.PreventGestureRecognition();
        e.Handled = true;
        if (!_settings.AnalogSpeed) return;
        var room = delta.X < 0 ? _origin.X : Bounds.Width - _origin.X;
        var reach = Math.Clamp(room - 6, 24, Math.Clamp(Bounds.Width * 0.28, 84, 160));
        var pace = DragPace.FromDrag(Speed.Speed, Math.Abs(delta.X) < 5 ? 0 : delta.X, reach);
        if (pace == _dragPace) return;
        _dragPace = pace;
        Speed.ShowDrag(pace);
        if (pace.Reverse && _session?.BeginRewind() == true) Refresh();
    }

    private void EndPress(object? sender, PointerReleasedEventArgs e)
    {
        if (_heldPointer == e.Pointer)
        {
            e.Handled = true;
            EndHold();
            return;
        }
        if (_candidate != e.Pointer) return;
        var word = _pressedWord;
        CancelCandidate();
        if (word is not { } index || !_showingPage || _session is null ||
            ((Vector)(e.GetPosition(this) - _origin)).Length > Slop || Passage.HitWord(e.GetPosition(Passage)) != index) return;
        if (_settings.Definitions) Request(index, false);
        else
        {
            _session.Seek(index);
            Refresh();
        }
    }

    private void CancelCandidate()
    {
        _hold.Stop();
        _candidate = null;
        _pressedWord = null;
    }

    private void CancelPress()
    {
        CancelCandidate();
        var pointer = _heldPointer;
        _heldPointer = null;
        _pauseOnRelease = false;
        _dragPace = null;
        Speed.ShowDrag(null);
        if (pointer?.Captured == this) pointer.Capture(null);
    }

    private void EndHold()
    {
        if (_pauseOnRelease && !_spaceHeld) Pause();
        else CancelPress();
    }
}

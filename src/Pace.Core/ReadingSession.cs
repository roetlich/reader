namespace Pace.Core;

public sealed class ReadingSession(ReadingDocument document)
{
    // Small, index-aligned windows keep the requested mean without scanning an
    // entire book on open, seek or slider movement. No wall-clock catch-up.
    private const int WindowSize = 32;
    private readonly TimeSpan[] _dwells = new TimeSpan[Math.Min(WindowSize, document.Tokens.Count)];
    private int _windowStart = -1, _windowSpeed;
    private PhraseGrouper? _phrases;

    public ReadingDocument Document { get; } = document;
    // The selection is always a real token. Only forward playback can extend
    // the displayed range past that token.
    public Segment Frame { get; private set; } = new(0, 1);
    public int Index => Frame.Start;
    public bool Playing { get; private set; }
    public bool Finished { get; private set; }
    public Token Current => Document.Tokens[Index];
    public ReadOnlySpan<char> CurrentText => Document.AsSpan(Current);
    public Segment Sentence { get; private set; } = document.SegmentAt(0);
    public bool CanGoNext => Sentence.End < Document.Tokens.Count;

    public TimeSpan Delay(ReaderSettings settings) => Delay(settings.WordsPerMinute, settings.AdaptiveTiming);

    // A drag changes the next dwell, independently of the saved slider position.
    public TimeSpan Delay(int speed, bool adaptive)
    {
        if (!adaptive) return TimeSpan.FromMilliseconds(60_000d / speed) * Frame.Count;
        // A phrase can straddle two independently balanced timing windows.
        var delay = TimeSpan.Zero;
        for (var index = Index; index < Frame.End; index++)
        {
            var start = index / WindowSize * WindowSize;
            if (_windowStart != start || _windowSpeed != speed)
            {
                var count = Math.Min(WindowSize, Document.Tokens.Count - start);
                Pacing.Balance(Document, start, _dwells.AsSpan(0, count), speed);
                _windowStart = start;
                _windowSpeed = speed;
            }
            delay += _dwells[index - start];
        }
        return delay;
    }

    private void Select(int index, bool forward = false)
    {
        if (index < Sentence.Start || index >= Sentence.End) Sentence = Document.SegmentAt(index);
        var end = forward && _phrases is not null ? _phrases.End(index, Sentence.End) : index + 1;
        Frame = new(index, end);
    }

    public void Play(bool shortPhrases = false)
    {
        if (Finished) Seek(0);
        _phrases = shortPhrases ? _phrases ?? new(Document) : null;
        Select(Index, forward: true);
        Playing = true;
    }

    public void Pause()
    {
        Playing = false;
        Select(Finished ? Frame.End - 1 : Index);
    }

    // Switching direction interrupts a phrase. Give the selected word a
    // single rewind beat instead of making a drag wait out the whole phrase.
    public bool BeginRewind()
    {
        if (Frame.Count == 1) return false;
        Select(Index);
        return true;
    }

    public void Advance(bool reverse = false)
    {
        if (!Playing) return;
        if (reverse) Select(Math.Max(0, Index - 1));
        else if (Frame.End < Document.Tokens.Count) Select(Frame.End, forward: true);
        else
        {
            // Give the final token its entire dwell, and keep it visible for review.
            Finished = true;
            Pause();
        }
    }

    public void Previous()
    {
        if (Index > 0) Seek(Document.SegmentAt(Index - 1).Start);
    }

    public void Next()
    {
        if (CanGoNext) Seek(Sentence.End);
    }

    public void Seek(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Document.Tokens.Count);
        Select(index);
        Finished = false;
        Playing = false;
    }
}

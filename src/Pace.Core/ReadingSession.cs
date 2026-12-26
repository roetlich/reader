namespace Pace.Core;

public sealed class ReadingSession(ReadingDocument document)
{
    // Small, index-aligned windows keep the requested mean without scanning an
    // entire book on open, seek or slider movement. No wall-clock catch-up.
    private const int WindowSize = 32;
    private readonly TimeSpan[] _dwells = new TimeSpan[Math.Min(WindowSize, document.Tokens.Count)];
    private int _windowStart = -1, _windowSpeed;

    public ReadingDocument Document { get; } = document;
    public int Index { get; private set; }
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
        if (!adaptive) return TimeSpan.FromMilliseconds(60_000d / speed);
        var start = Index / WindowSize * WindowSize;
        if (_windowStart != start || _windowSpeed != speed)
        {
            var count = Math.Min(WindowSize, Document.Tokens.Count - start);
            Pacing.Balance(Document, start, _dwells.AsSpan(0, count), speed);
            _windowStart = start;
            _windowSpeed = speed;
        }
        return _dwells[Index - start];
    }

    public void Play()
    {
        if (Finished) Seek(0);
        Playing = true;
    }

    public void Pause() => Playing = false;

    public void Advance(bool reverse = false)
    {
        if (!Playing) return;
        if (reverse)
        {
            if (Index == 0) return;
            Index--;
            if (Index < Sentence.Start) Sentence = Document.SegmentAt(Index);
        }
        else if (Index + 1 < Document.Tokens.Count)
        {
            Index++;
            if (Index == Sentence.End) Sentence = Document.SegmentAt(Index);
        }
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
        Index = index;
        Sentence = Document.SegmentAt(index);
        Finished = false;
        Pause();
    }
}

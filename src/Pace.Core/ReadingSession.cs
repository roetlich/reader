namespace Pace.Core;

public sealed class ReadingSession(ReadingDocument document)
{
    public ReadingDocument Document { get; } = document;
    public int Index { get; private set; }
    public bool Playing { get; private set; }
    public bool Finished { get; private set; }
    public Token Current => Document.Tokens[Index];
    public ReadOnlySpan<char> CurrentText => Document.AsSpan(Current);
    public Segment Sentence { get; private set; } = document.SegmentAt(0);
    public bool CanGoNext => Sentence.End < Document.Tokens.Count;
    public TimeSpan Delay(ReaderSettings settings) =>
        Pacing.Duration(CurrentText, Current.Kind, Index + 1 == Sentence.End, settings);

    public void Play()
    {
        if (Finished) Seek(0);
        Playing = true;
    }

    public void Pause() => Playing = false;

    public void Advance()
    {
        if (!Playing) return;
        if (Index + 1 < Document.Tokens.Count)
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

    private void Seek(int index)
    {
        Index = index;
        Sentence = Document.SegmentAt(index);
        Finished = false;
        Pause();
    }
}

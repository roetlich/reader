using System.Globalization;
using System.Text;

namespace Pace.Core;

public static class Pacing
{
    // A small familiarity proxy, not a grammatical stop list. Never shorten negation or code identifiers.
    private static readonly HashSet<string> FamiliarWords = [with(StringComparer.OrdinalIgnoreCase),
        "a", "an", "the", "of", "to", "in", "on", "at", "by", "for", "is", "as", "it",
        "der", "das", "ein", "und", "le", "la", "les", "de", "un", "une", "et", "el", "los", "las"
    ];

    // Work in grapheme clusters, not UTF-16 code units. Quotes don't move the fixed focal letter.
    public static Range Focus(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty) return 0..0;
        if (Ascii.IsValid(text))
        {
            int first = 0, end = text.Length;
            while (first < end && !char.IsAsciiLetterOrDigit(text[first])) first++;
            if (first == end) first = 0;
            else while (end > first && !char.IsAsciiLetterOrDigit(text[end - 1])) end--;
            var index = first + (end - first) * 2 / 5;
            // A phrase's pivot can land on the gap in “New York” or the dot
            // in a title. Move to the next actual letter or digit in that case.
            if (!char.IsAsciiLetterOrDigit(text[index]) && text.ContainsAny(' ', '\n'))
                while (index + 1 < end && !char.IsAsciiLetterOrDigit(text[index])) index++;
            return index..(index + 1);
        }

        // Count graphemes without allocating a boundary array for every word.
        int count = 0, leading = -1, trailing = 0;
        for (int i = 0; i < text.Length; i += StringInfo.GetNextTextElementLength(text[i..]))
        {
            if (StartsWithLetterOrDigit(text[i..]))
            {
                if (leading < 0) leading = count;
                trailing = count + 1;
            }
            count++;
        }
        var pivot = leading < 0 ? count * 2 / 5 : leading + (trailing - leading) * 2 / 5;
        var start = 0;
        for (var i = 0; i < pivot; i++) start += StringInfo.GetNextTextElementLength(text[start..]);
        if (leading >= 0 && text.ContainsAny(" \n\u00a0\u202f"))
            while (!StartsWithLetterOrDigit(text[start..])) start += StringInfo.GetNextTextElementLength(text[start..]);
        return start..(start + StringInfo.GetNextTextElementLength(text[start..]));
    }

    private static bool StartsWithLetterOrDigit(ReadOnlySpan<char> text) =>
        Rune.DecodeFromUtf16(text, out var rune, out _) == System.Buffers.OperationStatus.Done && Rune.IsLetterOrDigit(rune);

    // Raw relative durations, including punctuation. Balance applies the same
    // scale to every token so the selected WPM includes these holds.
    public static TimeSpan Duration(ReadOnlySpan<char> text, TokenKind kind, bool segmentEnd, ReaderSettings settings)
    {
        var beat = 60_000d / settings.WordsPerMinute;
        return settings.AdaptiveTiming ? AdaptiveDuration(text, kind, segmentEnd, beat) : TimeSpan.FromMilliseconds(beat);
    }

    private static TimeSpan AdaptiveDuration(ReadOnlySpan<char> text, TokenKind kind, bool segmentEnd, double beat)
    {
        var word = ReadingDocument.WithoutClosers(text);
        var length = 0;
        if (word.Length > 6)
        {
            foreach (var rune in word.EnumerateRunes())
                if (Rune.IsLetterOrDigit(rune) && ++length == 14) break;
        }

        // See science.md: deliberately smaller than raw gaze differences. Boundaries never stack.
        var weight = 1 + Math.Clamp(0.02 * (length - 6), 0, 0.15);
        if (!segmentEnd && kind == TokenKind.Text && text.Length <= 3 && FamiliarWords.GetAlternateLookup<ReadOnlySpan<char>>().Contains(text))
            weight = 0.94;
        if (!segmentEnd && kind == TokenKind.Operator && text.Length == 1 && "()[]{}.,:;".Contains(text[0]))
            weight = 0.85;

        var pause = 0d;
        if (segmentEnd) pause = Math.Clamp(beat * 0.30, 50, 120);
        else if (kind == TokenKind.Text && !word.IsEmpty && word[^1] is ',' or ':' or ';' or '—' or '，' or '；' or '：')
            pause = Math.Clamp(beat * 0.10, 20, 35);
        return TimeSpan.FromMilliseconds(beat * weight + pause);
    }

    internal static void Balance(ReadingDocument document, int start, Span<TimeSpan> dwells, int speed)
    {
        var beat = 60_000d / speed;
        long total = 0;
        var end = start;
        for (var i = 0; i < dwells.Length; i++)
        {
            var index = start + i;
            if (index == end) end = document.SegmentAt(index).End;
            var token = document.Tokens[index];
            dwells[i] = AdaptiveDuration(document.AsSpan(token), token.Kind, index + 1 == end, beat);
            total += dwells[i].Ticks;
        }

        // The UI timer has millisecond precision. Round cumulative boundaries so
        // fractional milliseconds don't accumulate, even at the fastest setting.
        var budget = beat * dwells.Length;
        long elapsed = 0;
        var previous = 0;
        foreach (ref var dwell in dwells)
        {
            elapsed += dwell.Ticks;
            var next = (int)Math.Round(elapsed * budget / total);
            dwell = TimeSpan.FromMilliseconds(next - previous);
            previous = next;
        }
    }
}

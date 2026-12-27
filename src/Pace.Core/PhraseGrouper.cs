using System.Globalization;
using System.Runtime.InteropServices;

namespace Pace.Core;

// One session-local window. Align it to the source, not to the reader's path:
// seeking directly to a word must give the same result as reading up to it.
internal sealed class PhraseGrouper(ReadingDocument document)
{
    internal const int MaxCharacters = 18;
    private const int Block = 256, Margin = 128, Window = Block + 2 * Margin;
    private readonly Term[] _terms = new Term[Math.Min(Window, document.Tokens.Count)];
    private readonly Dictionary<Token, int> _counts = new(2 * Math.Min(Window, document.Tokens.Count), new Spelling(document));
    private int _block = -1, _start;

    // Trim only for evidence. The frame itself always includes the original
    // punctuation and gaps, and never moves the start of the selected word.
    private enum Role { Other, Word, Name, Title, Initial }
    private readonly record struct Term(Token Text, Role Role)
    {
        public bool Content => Role is Role.Word or Role.Name;
    }

    public int End(int index, int sentenceEnd)
    {
        var single = index + 1;
        var tokens = document.Tokens;
        if (single == sentenceEnd || tokens[index].Kind != TokenKind.Text ||
            tokens[single].End - tokens[index].Offset > MaxCharacters) return single;

        if (index / Block != _block) Analyze(index / Block);
        var first = _terms[index - _start];
        var second = _terms[single - _start];
        if (!CanJoin(first, second)) return single;

        // Prefer a complete link label over a capitalization guess. In
        // “President Joe Biden” the link starts one word after the title.
        if (document.HasAnchorLabels)
        {
            var label = LabelLength(index, sentenceEnd);
            if (label > 0) return index + label;
            if (LabelLength(single, sentenceEnd) > 0) return single;
        }
        if (first.Role == Role.Other)
            return Number(document.AsSpan(first.Text)) && Unit(document.AsSpan(second.Text)) ? single + 1 : single;

        if (first.Content && second.Content && Same(first, second)) return single;
        var startsName = first.Role is Role.Name or Role.Title or Role.Initial;
        // Don't consume the beginning of a name just because a verb often precedes it.
        var associated = first.Content && second.Role == Role.Word && Associated(first.Text, second.Text);
        var thirdIndex = single + 1;
        if (thirdIndex < sentenceEnd)
        {
            var third = _terms[thirdIndex - _start];
            if (third.Content && CanJoin(second, third))
            {
                var fits = tokens[thirdIndex].End - tokens[index].Offset <= MaxCharacters &&
                    (!document.HasAnchorLabels || LabelLength(thirdIndex, sentenceEnd) == 0);
                if (fits && first.Role == Role.Name && third.Role == Role.Name &&
                    document.AsSpan(second.Text) is "de" or "da" or "di" or "del" or "van" or "von" or "bin" or "ibn")
                    return thirdIndex + 1;

                if (startsName && second.Role is Role.Name or Role.Initial && third.Role == Role.Name)
                {
                    // In “Suddenly Prince Andrew”, prefer an established name
                    // over a one-off capitalized lead-in, even if all three fit.
                    if (first.Role == Role.Name && second.Role == Role.Name &&
                        Together(second.Text, third.Text) >= 2 && Together(first.Text, second.Text) == 1) return single;
                    if (fits && !Same(first, third) && !Same(second, third)) return thirdIndex + 1;
                }
                if (fits && associated && third.Role == Role.Word && !Same(first, third) &&
                    !Same(second, third) && Associated(second.Text, third.Text)) return thirdIndex + 1;
            }
        }
        if (startsName && second.Role == Role.Name || associated) return single + 1;
        return single;
    }

    private int LabelLength(int index, int sentenceEnd)
    {
        if (index + 1 >= sentenceEnd) return 0;
        var i = index - _start;
        var first = _terms[i].Text;
        var second = _terms[i + 1].Text;
        if (!Adjacent(first, second)) return 0;
        if (index + 2 < sentenceEnd && Adjacent(second, _terms[i + 2].Text) && Matches(i + 2)) return 3;
        return Matches(i + 1) ? 2 : 0;

        bool Matches(int last) => document.Tokens[_start + last].End - document.Tokens[index].Offset <= MaxCharacters &&
            document.HasAnchorLabel(document.Source.AsSpan(first.Offset.._terms[last].Text.End));
    }

    private bool Same(Term left, Term right) => left.Text.Length == right.Text.Length && _counts.Comparer.Equals(left.Text, right.Text);

    // The lookahead can encounter an oversized pair even when the first two
    // tokens fit. Only pairs as short as the ones indexed below can match.
    private int Together(Token left, Token right) => right.End - left.Offset > MaxCharacters
        ? 0 : _counts.GetValueOrDefault(Through(left, right));

    // A high conditional frequency in *both* directions rejects pairs that
    // merely occur often because one constituent is common in the passage.
    private bool Associated(Token left, Token right)
    {
        if (left.Length < 3 || right.Length < 3) return false;
        var together = Together(left, right);
        return together >= 2 && 4 * together >= 3 * Math.Max(_counts[left], _counts[right]);
    }

    private bool Adjacent(Token left, Token right) => left.Length > 0 && right.Length > 0 &&
        right.Offset == left.End + 1 && document.Source[left.End] is ' ' or '\u00a0' or '\u202f' or '\n';

    // Plain-text novels often wrap in the middle of a name. A lone newline
    // can also separate headings, so require another local occurrence across it.
    private bool CanJoin(Term left, Term right) => Adjacent(left.Text, right.Text) &&
        (document.Source[left.Text.End] != '\n' || left.Content && right.Content && Together(left.Text, right.Text) >= 2);

    private static Token Through(Token first, Token last) => new(first.Offset, last.End - first.Offset);

    private void Analyze(int block)
    {
        _block = block;
        _start = Math.Max(0, block * Block - Margin);
        var end = Math.Min(document.Tokens.Count, (block + 1) * Block + Margin);
        _counts.Clear();
        Term previous = default;
        for (var i = _start; i < end; i++)
        {
            var term = _terms[i - _start] = Describe(i);
            if (term.Content)
            {
                CollectionsMarshal.GetValueRefOrAddDefault(_counts, term.Text, out _)++;
                if (previous.Content && Adjacent(previous.Text, term.Text) && term.Text.End - previous.Text.Offset <= MaxCharacters)
                    CollectionsMarshal.GetValueRefOrAddDefault(_counts, Through(previous.Text, term.Text), out _)++;
            }
            previous = term;
        }
    }

    // Compare short source slices directly; never intern or copy the vocabulary of a book.
    private sealed class Spelling(ReadingDocument source) : IEqualityComparer<Token>
    {
        // Keys contain at most one separator. A wrapped pair must match a
        // space-separated occurrence without allocating a normalized string.
        private ReadOnlySpan<char> Key(Token token, Span<char> buffer)
        {
            var text = source.AsSpan(token);
            var separator = text.IndexOfAny('\n', '\u00a0', '\u202f');
            if (separator < 0) return text;
            text.CopyTo(buffer);
            buffer[separator] = ' ';
            return buffer[..text.Length];
        }

        public bool Equals(Token x, Token y) => Key(x, stackalloc char[MaxCharacters])
            .Equals(Key(y, stackalloc char[MaxCharacters]), StringComparison.OrdinalIgnoreCase);
        public int GetHashCode(Token token) => string.GetHashCode(Key(token, stackalloc char[MaxCharacters]), StringComparison.OrdinalIgnoreCase);
    }

    // Common sentence starters and function words are especially misleading
    // before a capitalized name ("When Alice ...", "The New York ...").
    private static readonly HashSet<string> Boundaries = [with(StringComparer.OrdinalIgnoreCase),
        "an", "the", "of", "and", "or", "but", "as", "at", "on", "in", "by", "to", "for", "with", "from", "into",
        "if", "when", "then", "how", "why", "what", "who", "which", "where", "after", "before", "so", "now", "there", "here",
        "while", "though", "during", "near", "only", "even", "many", "see", "visit", "meet", "can", "have",
        "again", "suddenly", "already", "perhaps", "until", "about", "although", "through", "behind", "beside", "above", "let",
        "I", "he", "she", "it", "we", "they", "you", "me", "my", "his", "her", "its", "our", "your", "their", "all", "this",
        "that", "these", "those", "no", "not", "never", "is", "are", "was", "were", "be", "had", "has", "do", "did", "said"
    ];

    private Term Describe(int index)
    {
        var token = document.Tokens[index];
        if (token.Kind != TokenKind.Text || token.Length > MaxCharacters ||
            index > 0 && document.Tokens[index - 1].End == token.Offset) return default;
        var word = document.AsSpan(token).TrimStart("\"'“‘«‹([{");
        var start = token.End - word.Length;
        if (word is "Mr." or "Mrs." or "Ms." or "Dr." or "Prof." or "St.") return new(new(start, word.Length), Role.Title);
        if (word is [var initial, '.'] && char.IsUpper(initial)) return new(new(start, 2), Role.Initial);
        word = word.TrimEnd("\"'”’»›)]}.,;:!?…");
        var core = new Token(start, word.Length);
        if (word.Length < 2 || !char.IsLetter(word[0])) return new(core, Role.Other);
        var apostrophe = word.IndexOfAny('\'', '’');
        if (Boundaries.GetAlternateLookup<ReadOnlySpan<char>>().Contains(apostrophe < 0 ? word : word[..apostrophe]))
            return new(core, Role.Other);
        var capital = char.IsUpper(word[0]);
        if (capital && char.IsUpper(word[1])) return new(core, Role.Other);
        for (var i = 1; i < word.Length; i++)
        {
            var c = word[i];
            if (char.IsLetter(c) || char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is '\'' or '’' or '-' && i + 1 < word.Length && char.IsLetter(word[i + 1])) continue;
            return new(core, Role.Other);
        }
        return new(core, capital ? Role.Name : Role.Word);
    }

    private static bool Number(ReadOnlySpan<char> value)
    {
        if (value[0] is '+' or '-' or '−') value = value[1..];
        if (value.IsEmpty || !char.IsDigit(value[0]) || !char.IsDigit(value[^1])) return false;
        var separator = false;
        foreach (var c in value)
        {
            if (char.IsDigit(c)) continue;
            if (separator || c is not ('.' or ',')) return false;
            separator = true;
        }
        return true;
    }

    private static bool Unit(ReadOnlySpan<char> value) => value is
        "mm" or "cm" or "m" or "km" or "m²" or "km²" or "m³" or "ft" or "yd" or "mi" or "m/s" or "km/h" or "mph" or
        "mg" or "g" or "kg" or "oz" or "lb" or "lbs" or "ml" or "mL" or "L" or "°C" or "°F" or "%" or "percent" or
        "ms" or "s" or "min" or "h" or "Hz" or "MHz" or "GHz" or "W" or "kW" or "MW" or "kWh" or "MB" or "GB" or
        "meters" or "metres" or "miles" or "feet" or "seconds" or "minutes" or "hours" or "days" or "years";
}

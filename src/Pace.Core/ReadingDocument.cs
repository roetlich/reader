using System.Buffers;
using System.Globalization;
using System.Text;

namespace Pace.Core;

public enum TokenKind : byte { Text, Identifier, Keyword, Number, Operator, String, Comment }

// Store ranges into one immutable source. A book doesn't need a managed string for each word.
public readonly record struct Token(int Offset, int Length, TokenKind Kind = TokenKind.Text)
{
    // Even a single grapheme can have thousands of combining marks. The document
    // limit fits in 23 bits, leaving a byte for kind without padding every token.
    private readonly int _lengthAndKind = (Length << 8) | (byte)Kind;
    public int Length => _lengthAndKind >> 8;
    public TokenKind Kind => (TokenKind)(_lengthAndKind & 0xff);
    public int End => Offset + Length;
}

// Half-open token interval, representing a sentence, source line, or visible excerpt.
public readonly record struct Segment(int Start, int End);

public sealed partial class ReadingDocument
{
    public const int MaxCharacters = 4_000_000;

    private static readonly HashSet<string> CodeExtensions = [with(StringComparer.OrdinalIgnoreCase),
        ".cs", ".fs", ".js", ".ts", ".tsx", ".jsx", ".py", ".go", ".rs", ".c", ".h", ".cpp", ".hpp",
        ".java", ".kt", ".swift", ".rb", ".php", ".sh", ".sql", ".json", ".css", ".html", ".xml", ".axaml",
        ".cc", ".cxx", ".csproj", ".mjs", ".cjs", ".vue", ".lua", ".dart", ".scala", ".toml", ".yaml", ".yml", ".diff", ".patch"
    ];

    private readonly List<Token> _tokens;
    private readonly List<int> _starts;
    public string Source { get; }
    public string Title { get; }
    public IReadOnlyList<Token> Tokens => _tokens;

    public ReadingDocument(string source, string title) : this(source, title, article: false) { }

    // A page heading can look like a filename (e.g. Node.js), and prose can end in ");".
    // For structured articles the extractor already marks the code blocks explicitly.
    internal static ReadingDocument Article(string source, string title) => new(source, title, article: true);

    private ReadingDocument(string source, string title, bool article)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw new InvalidDataException("There’s no text to read.");
        if (source.Length > MaxCharacters)
            throw new InvalidDataException("Choose text under four million characters.");
        if (source.Contains('\0'))
            throw new InvalidDataException("Choose a plain text or source file.");

        Source = source.ReplaceLineEndings("\n");
        Title = title;
        var sourceFile = !article && CodeExtensions.Contains(Path.GetExtension(title));
        // Allow for spaces and punctuation. Underestimating by even one word
        // otherwise causes List to double and copy a book-sized array.
        _tokens = new(Source.Length / (sourceFile ? 3 : 5) + 1);
        _starts = new(Source.Length / 48 + 1);
        Tokenize(sourceFile, article);
        if (_tokens.Count == 0) throw new InvalidDataException("There’s no text to read.");
    }

    public static async Task<ReadingDocument> FromStreamAsync(Stream stream, string title)
    {
        // Storage providers (notably Android and the browser) may return non-seekable streams.
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true),
            detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var pool = ArrayPool<char>.Shared;
        var buffer = pool.Rent(8192);
        try
        {
            var length = 0;
            while (true)
            {
                if (length == buffer.Length)
                {
                    var larger = pool.Rent(Math.Min(MaxCharacters + 1, length * 2));
                    buffer.CopyTo(larger, 0);
                    pool.Return(buffer, clearArray: true);
                    buffer = larger;
                }
                var count = await reader.ReadAsync(buffer.AsMemory(length)).ConfigureAwait(false);
                if (count == 0) break;
                length += count;
                if (length > MaxCharacters)
                    throw new InvalidDataException("Choose a file under four million characters.");
            }
            // Compact CRLF in the scratch buffer before making the immutable string.
            // The constructor still normalizes other Unicode line separators.
            var text = buffer.AsSpan(0, length);
            var first = text.IndexOf('\r');
            if (first >= 0)
            {
                var dest = first;
                for (var i = first; i < text.Length; i++)
                {
                    var c = text[i];
                    if (c == '\r')
                    {
                        c = '\n';
                        if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                    }
                    text[dest++] = c;
                }
                text = text[..dest];
            }
            return new(text.ToString(), title);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("Choose a UTF-8 text or source file.");
        }
        finally { pool.Return(buffer, clearArray: true); }
    }

    public Segment SegmentAt(int index)
    {
        var i = _starts.BinarySearch(index);
        if (i < 0) i = ~i - 1;
        return new(_starts[i], i + 1 < _starts.Count ? _starts[i + 1] : _tokens.Count);
    }

    public ReadOnlySpan<char> AsSpan(Token token) => Source.AsSpan(token.Offset, token.Length);
    public ReadOnlyMemory<char> MemoryOf(Segment segment) => Source.AsMemory()[_tokens[segment.Start].Offset.._tokens[segment.End - 1].End];
    public string TextOf(Segment segment) => MemoryOf(segment).ToString();

    // Keep pathological unbroken strings (URLs, encoded data, minified source) from yielding
    // a multi-megabyte glyph run or shrinking beyond visibility. Never split a grapheme in two.
    private void AddToken(int offset, int length, TokenKind kind = TokenKind.Text)
    {
        const int chunkLength = 32;
        while (length > chunkLength)
        {
            var chunk = 0;
            for (var i = 0; i < chunkLength && chunk < length; i++)
                chunk += StringInfo.GetNextTextElementLength(Source.AsSpan(offset + chunk, length - chunk));
            if (chunk == length) break;
            _tokens.Add(new(offset, chunk, kind));
            offset += chunk;
            length -= chunk;
        }
        _tokens.Add(new(offset, length, kind));
    }

    public Segment Excerpt(int index, int maxCharacters)
    {
        var sentence = SegmentAt(index);
        int start = index, end = index + 1;
        while (start > sentence.Start || end < sentence.End)
        {
            var left = start > sentence.Start && _tokens[end - 1].End - _tokens[start - 1].Offset <= maxCharacters;
            var right = end < sentence.End && _tokens[end].End - _tokens[start].Offset <= maxCharacters;
            if (!left && !right) break;
            if (left && (!right || index - start < end - index)) start--;
            else end++;
        }
        return new(start, end);
    }

    // A soft wrap can continue a sentence. A blank line or a line of code is a hard boundary.
    private void Tokenize(bool sourceFile, bool article)
    {
        var newSentence = true;
        var fenced = false;
        foreach (var range in Source.AsSpan().Split('\n'))
        {
            var line = Source.AsSpan(range);
            var trimmed = line.Trim();
            if (trimmed.IsEmpty)
            {
                newSentence = true;
                continue;
            }
            if (!sourceFile && trimmed.StartsWith("```"))
            {
                fenced = !fenced;
                newSentence = true;
                continue;
            }
            if (sourceFile || fenced || !article && LooksLikeCode(trimmed))
            {
                _starts.Add(_tokens.Count);
                TokenizeCode(line, range.Start.Value);
                newSentence = true;
                continue;
            }

            newSentence = TokenizeWords(line, range.Start.Value, TokenKind.Text, newSentence);
        }
    }

    // Prose, strings and comments share a linear scan. Ideographic sentence marks
    // can delimit adjacent sentences without spaces; keep their closing quotes.
    private bool TokenizeWords(ReadOnlySpan<char> text, int offset, TokenKind kind, bool newSentence = false)
    {
        for (var i = 0; i < text.Length;)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }
            var start = i;
            do
            {
                if (text[i++] is '。' or '！' or '？')
                {
                    while (i < text.Length && text[i] is '。' or '！' or '？') i++;
                    while (i < text.Length && text[i] is '”' or '’' or '」' or '』') i++;
                    break;
                }
            }
            while (i < text.Length && !char.IsWhiteSpace(text[i]));
            if (newSentence) _starts.Add(_tokens.Count);
            AddToken(offset + start, i - start, kind);
            newSentence = kind == TokenKind.Text && EndsSentence(text[start..i], text[i..]);
        }
        return newSentence;
    }

    private static readonly HashSet<string> Abbreviations = [with(StringComparer.OrdinalIgnoreCase),
        "Dr.", "Mr.", "Mrs.", "Ms.", "Prof.", "St.", "e.g.", "i.e.", "vs.", "Fig.", "z.B.", "bzw.", "lit.", "cf."
    ];

    internal static ReadOnlySpan<char> WithoutClosers(ReadOnlySpan<char> word) => word.TrimEnd("\"'”’»›)]}」』");

    private static bool EndsSentence(ReadOnlySpan<char> word, ReadOnlySpan<char> following)
    {
        if (char.IsAsciiLetterOrDigit(word[^1])) return false;
        var text = WithoutClosers(word);
        if (text.IsEmpty) return false;
        if (text[^1] is '!' or '?' or '…' or '。' or '！' or '？') return true;
        if (text[^1] != '.') return false;
        text = text.TrimStart("\"'“‘«‹([{");
        // Avoid splitting an encyclopedia lead at “c. 428 B.C.E.) was …”, but still
        // allow the same abbreviation to end a sentence before a capitalized word.
        if (following.TrimStart() is [var next, ..])
        {
            if (char.IsDigit(next) && text is "c." or "ca." or "p." or "pp.") return false;
            if (char.IsLower(next) && text.Length >= 4 && text[^3] == '.' && char.IsLetter(text[^2])) return false;
        }
        return !(text.Length == 2 && char.IsUpper(text[0])) && !Abbreviations.GetAlternateLookup<ReadOnlySpan<char>>().Contains(text);
    }
}

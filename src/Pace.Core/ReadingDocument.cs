using System.Buffers;
using System.Diagnostics;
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

// Half-open token interval: a playback frame, sentence, source line or visible excerpt.
public readonly record struct Segment(int Start, int End)
{
    public int Count => End - Start;
}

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
    private HashSet<string>? AnchorLabels { get; init; }
    internal bool HasAnchorLabels => AnchorLabels is { Count: > 0 };
    internal bool HasAnchorLabel(ReadOnlySpan<char> label) => AnchorLabels is not null &&
        AnchorLabels.GetAlternateLookup<ReadOnlySpan<char>>().Contains(label);

    public string Source { get; }
    public string Title { get; }
    public IReadOnlyList<Token> Tokens => _tokens;

    public ReadingDocument(string source, string title) : this(source, title, article: false, out var tokenizer) =>
        tokenizer.Scan(MaxCharacters);

    private ReadingDocument(string source, string title, bool article, out Tokenizer tokenizer)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw new InvalidDataException("There’s no text to read.");
        if (source.Length > MaxCharacters)
            throw new InvalidDataException("Choose text under four million characters.");
        if (source.Contains('\0'))
            throw new InvalidDataException("Choose a plain text or source file.");

        Source = source.ReplaceLineEndings("\n");
        Title = title;
        // A page heading can look like a filename (e.g. Node.js). Structured
        // articles already mark code blocks explicitly.
        var sourceFile = !article && CodeExtensions.Contains(Path.GetExtension(title));
        // Allow for spaces and punctuation. Underestimating by even one word
        // otherwise causes List to double and copy a book-sized array.
        _tokens = new(Source.Length / (sourceFile ? 3 : 5) + 1);
        _starts = new(Source.Length / 40 + 1);
        tokenizer = new(this, sourceFile, article);
    }

    public static Task<ReadingDocument> FromTextAsync(string source, string title, CancellationToken cancellation = default) =>
        ParseAsync(source, title, false, cancellation);

    internal static Task<ReadingDocument> ArticleAsync(string source, string title, CancellationToken cancellation,
        HashSet<string>? labels = null) => ParseAsync(source, title, true, cancellation, labels);

    private static async Task<ReadingDocument> ParseAsync(string source, string title, bool article,
        CancellationToken cancellation, HashSet<string>? labels = null)
    {
        cancellation.ThrowIfCancellationRequested();
        // Native clients can leave the UI thread. Single-threaded WebAssembly
        // needs to hand control back to the browser between batches instead.
        if (source.Length >= 32_768 && !OperatingSystem.IsBrowser() && SynchronizationContext.Current is not null)
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

        var document = new ReadingDocument(source, title, article, out var tokenizer) { AnchorLabels = labels };
        var started = OperatingSystem.IsBrowser() ? Stopwatch.GetTimestamp() : 0;
        while (!tokenizer.Scan(16_384))
        {
            cancellation.ThrowIfCancellationRequested();
            if (OperatingSystem.IsBrowser() && Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 10)
            {
                await Task.Delay(1, cancellation).ConfigureAwait(false);
                started = Stopwatch.GetTimestamp();
            }
        }
        return document;
    }

    public static async Task<ReadingDocument> FromStreamAsync(Stream stream, string title, CancellationToken cancellation = default)
    {
        // Storage providers (notably Android and the browser) may return non-seekable streams.
        cancellation.ThrowIfCancellationRequested();
        // Each browser read crosses the JS boundary and slices a Blob.
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true),
            detectEncodingFromByteOrderMarks: true, bufferSize: OperatingSystem.IsBrowser() ? 32_768 : 1024, leaveOpen: true);
        var pool = ArrayPool<char>.Shared;
        var initialSize = stream.CanSeek ? (int)Math.Clamp(stream.Length - stream.Position, 8192, MaxCharacters + 1) : 8192;
        var buffer = pool.Rent(initialSize);
        string source;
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
                var count = await reader.ReadAsync(buffer.AsMemory(length), cancellation).ConfigureAwait(false);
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
            source = text.ToString();
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("Choose a UTF-8 text or source file.");
        }
        finally { pool.Return(buffer, clearArray: true); }
        return await FromTextAsync(source, title, cancellation).ConfigureAwait(false);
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
        // In normalized lines, each ASCII character is a single grapheme.
        var ascii = length > chunkLength && Ascii.IsValid(Source.AsSpan(offset, length));
        while (length > chunkLength)
        {
            var chunk = chunkLength;
            if (!ascii)
            {
                chunk = 0;
                for (var i = 0; i < chunkLength && chunk < length; i++)
                    chunk += StringInfo.GetNextTextElementLength(Source.AsSpan(offset + chunk, length - chunk));
                if (chunk == length) break;
            }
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

    // A batch may stop inside a line, but only between complete words or lexemes.
    // Keep the line classification, fence and sentence state across that boundary.
    private struct Tokenizer(ReadingDocument document, bool sourceFile, bool article)
    {
        private int _next, _lineEnd;
        private bool _newSentence = true, _fenced, _code;

        public bool Scan(int budget)
        {
            var source = document.Source.AsSpan();
            var stop = Math.Min(source.Length, _next + budget);
            while (_next < stop)
            {
                if (_next >= _lineEnd)
                {
                    var separator = source[_next..].IndexOf('\n');
                    _lineEnd = separator < 0 ? source.Length : _next + separator;
                    var trimmed = source[_next.._lineEnd].Trim();
                    if (trimmed.IsEmpty || !sourceFile && trimmed.StartsWith("```"))
                    {
                        if (!trimmed.IsEmpty) _fenced = !_fenced;
                        _newSentence = true;
                        _next = _lineEnd + 1;
                        continue;
                    }
                    _code = sourceFile || _fenced || !article && LooksLikeCode(trimmed);
                    if (_code)
                    {
                        document._starts.Add(document._tokens.Count);
                        _newSentence = true;
                    }
                }
                var line = source[_next.._lineEnd];
                _next += _code ? document.TokenizeCode(line, _next, stop - _next)
                    : document.TokenizeWords(line, _next, TokenKind.Text, ref _newSentence, stop - _next);
                if (_next == _lineEnd) _next++;
            }
            if (_next < source.Length) return false;
            if (document._tokens.Count == 0) throw new InvalidDataException("There’s no text to read.");
            return true;
        }
    }

    // Prose, strings and comments share a linear scan. Ideographic sentence marks
    // can delimit adjacent sentences without spaces; keep their closing quotes.
    private int TokenizeWords(ReadOnlySpan<char> text, int offset, TokenKind kind, ref bool newSentence, int budget)
    {
        var stop = Math.Min(text.Length, budget);
        var i = 0;
        while (i < stop)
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
        return i;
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

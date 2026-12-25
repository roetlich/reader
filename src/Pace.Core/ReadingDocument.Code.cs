using System.Buffers;
using System.Text.RegularExpressions;

namespace Pace.Core;

public sealed partial class ReadingDocument
{
    private static readonly HashSet<string> Keywords = [with(StringComparer.Ordinal),
        "abstract", "as", "async", "await", "bool", "break", "case", "catch", "class", "const", "continue",
        "def", "default", "do", "double", "else", "enum", "export", "extends", "false", "finally", "float",
        "fn", "for", "foreach", "from", "func", "function", "if", "import", "in", "int", "interface", "internal",
        "is", "let", "long", "match", "namespace", "new", "null", "override", "package", "private", "protected",
        "public", "readonly", "record", "return", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "type", "using", "var", "void", "while", "with", "yield"
    ];

    // All code patterns below except a bare return statement require one of these
    // characters. Skip the regex for the common case of ordinary prose.
    private static readonly SearchValues<char> CodeMarkers = SearchValues.Create("/{}(;:=");
    private static bool LooksLikeCode(ReadOnlySpan<char> line) =>
        (line.ContainsAny(CodeMarkers) || line.StartsWith("return")) && CodeLine().IsMatch(line);

    [GeneratedRegex("""
        ^(?:// | /\* | [\{\}] | (?:if|for|while|switch) \s* \( | [\w.]+ \( )
        | ^(?:def|fn|func|class|interface|namespace|import|using|var|let|const|public|private|return|static|int|float|string|bool) \b .* [;:({=]
        | ^[\w.]+ \s* [+*/-]? = [^=] | ^return \s+ [\w.]+$ | [)\]] \s* [;{]$ | => | \+\+;
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex CodeLine();

    // Language-agnostic, line-oriented lexer. Keep compound operators and numeric literals intact.
    [GeneratedRegex("""
        //.* | \#.* | "(?:\\.|[^"\\])*" | '(?:\\.|[^'\\])*' | `[^`]*`
        | 0[xX][a-fA-F\d_]+ | \d[\d_]*(?:\.\d+)?(?:[eE][+-]?\d+)?
        | [\p{L}_$][\p{L}\p{M}\d_$]*
        | === | !== | \?\?= | => | -> | :: | \?\. | \?\? | && | \|\| | \+\+ | -- | << | >> | [!=<>+*/%-]=
        | [\uD800-\uDBFF][\uDC00-\uDFFF] | \S
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Lexemes();

    private int TokenizeCode(ReadOnlySpan<char> line, int lineOffset, int budget)
    {
        var keywords = Keywords.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var match in Lexemes().EnumerateMatches(line))
        {
            if (match.Index >= budget) return match.Index;
            var start = lineOffset + match.Index;
            var value = line.Slice(match.Index, match.Length);
            var kind = value[0] switch
            {
                '#' => TokenKind.Comment,
                '/' when value.StartsWith("//") => TokenKind.Comment,
                '"' or '\'' or '`' when value.Length > 1 => TokenKind.String,
                var c when char.IsDigit(c) => TokenKind.Number,
                var c when char.IsLetter(c) || c is '_' or '$' =>
                    keywords.Contains(value) ? TokenKind.Keyword : TokenKind.Identifier,
                _ => TokenKind.Operator
            };
            if (kind is TokenKind.String or TokenKind.Comment)
            {
                var newSentence = false;
                TokenizeWords(value, start, kind, ref newSentence, value.Length);
            }
            else if (kind == TokenKind.Identifier && value.Length > 6)
            {
                // Read HTTPRequest_id as HTTP, Request, _id; the paused line uses the original spacing.
                var part = 0;
                for (var i = 1; i < value.Length; i++)
                {
                    var previous = value[i - 1];
                    var split = value[i] == '_' && previous != '_' || char.IsUpper(value[i]) &&
                        (char.IsLower(previous) || char.IsDigit(previous) ||
                         char.IsUpper(previous) && i + 1 < value.Length && char.IsLower(value[i + 1]));
                    if (!split) continue;
                    AddToken(start + part, i - part, kind);
                    part = i;
                }
                AddToken(start + part, value.Length - part, kind);
            }
            else AddToken(start, match.Length, kind);
        }
        return line.Length;
    }
}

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

    // Prefer prose when a pasted line is ambiguous. Explicit source files and fenced blocks bypass this check.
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

    [GeneratedRegex(@"(?<=[\p{Ll}\d])(?=\p{Lu})|(?<=\p{Lu})(?=\p{Lu}\p{Ll})|(?<=[^_])(?=_)")]
    private static partial Regex IdentifierBreaks();

    private void TokenizeCode(ReadOnlySpan<char> line, int lineOffset)
    {
        var keywords = Keywords.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var match in Lexemes().EnumerateMatches(line))
        {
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
                foreach (var word in ProseWords().EnumerateMatches(value))
                    AddToken(start + word.Index, word.Length, kind);
            }
            else if (kind == TokenKind.Identifier && value.Length > 6)
            {
                // Read HTTPRequest_id as HTTP, Request, _id; the paused line uses the original spacing.
                foreach (var part in IdentifierBreaks().EnumerateSplits(value))
                    AddToken(start + part.Start.Value, part.End.Value - part.Start.Value, kind);
            }
            else AddToken(start, match.Length, kind);
        }
    }
}

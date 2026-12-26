using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using Pace.Core;

namespace Pace.Views;

public sealed partial class PassageView
{
    private readonly record struct Block(int First, int Characters, int HardLines);

    private sealed class Page
    {
        private const int MaxCharacters = 1536;
        private const int MaxTokens = 192;

        public static bool ContinuesParagraph(ReadingDocument document, int index)
        {
            var words = document.Tokens;
            return index > 0 && index < words.Count && words[index - 1].Kind == TokenKind.Text &&
                words[index].Kind == TokenKind.Text &&
                document.Source.AsSpan(words[index - 1].End..words[index].Offset).Count('\n') < 2;
        }

        // Index ranges, not the text. Prefer a paragraph/line boundary near the cut. A single
        // giant paragraph remains seekable, and many short source lines get a realistic extent.
        public static Block[] Index(ReadingDocument document)
        {
            var words = document.Tokens;
            var blocks = new List<Block>(Math.Max(document.Source.Length / MaxCharacters, words.Count / MaxTokens) + 1);
            var first = 0;
            while (first < words.Count)
            {
                var end = Math.Min(first + MaxTokens, words.Count);
                var start = words[first].Offset;
                var limit = Math.Min(start + MaxCharacters, words[end - 1].End);
                if (end < words.Count || limit < words[end - 1].End)
                {
                    var tail = document.Source.AsSpan((start + (limit - start) * 3 / 4)..limit);
                    var separator = tail.LastIndexOf("\n\n");
                    if (separator < 0 && words[end - 1].Kind != TokenKind.Text) separator = tail.LastIndexOf('\n');
                    if (separator >= 0) limit -= tail.Length - separator;
                }

                var next = first + 1;
                while (next < end)
                {
                    var mid = (next + end) / 2;
                    if (words[mid].Offset < limit) next = mid + 1;
                    else end = mid;
                }
                var length = Math.Min(words[next - 1].End - start, MaxCharacters);
                var source = document.Source.AsSpan(start, length);
                var breaks = words[first].Kind == TokenKind.Text ? 2 * source.Count("\n\n") : source.Count('\n');
                blocks.Add(new(first, length, 1 + Math.Min(breaks, 2 * (next - first - 1))));
                first = next;
            }
            return [.. blocks];
        }

        private readonly int _first;
        private readonly int[] _positions;
        private readonly int[] _lengths;
        private int _cachedIndex = -1;
        private Rect[] _bounds = [];

        public TextLayout Layout { get; }
        public double Gap { get; }
        public double Height { get; }
        public int Lines { get; }
        public int End { get; }

        public Page(ReadingDocument document, int first, int end, ReadingStyle style, double fontSize,
            double lineHeight, double width, bool canWrap)
        {
            _first = first;
            _positions = new int[end - first];
            _lengths = new int[end - first];
            var words = document.Tokens;
            var face = new Typeface(style.Family);
            var ink = style.Colors.For(TokenKind.Text);
            List<ValueSpan<TextRunProperties>>? spans = null;
            var text = new StringBuilder(Math.Min(words[end - 1].End - words[first].Offset, MaxCharacters));
            for (var i = first; i < end; i++)
            {
                var token = words[i];
                var previous = i == 0 ? default : words[i - 1];
                var gap = document.Source.AsSpan(previous.End..token.Offset);
                var line = gap.LastIndexOf('\n');
                var code = token.Kind != TokenKind.Text;
                var paragraph = i > 0 && (code != (previous.Kind != TokenKind.Text) ||
                    line > 0 && gap[..line].Contains('\n'));
                if (i == first)
                {
                    if (paragraph) Gap = lineHeight;
                }
                else if (paragraph) text.Append("\n\n");
                else if (code && line >= 0) text.Append('\n');
                else if (!code && !gap.IsEmpty)
                {
                    // Fold soft breaks but retain intentional Unicode spaces, including NBSP.
                    var space = gap is [> '\u007f'] ? gap[0] : ' ';
                    text.Append(space, style.WideSpacing ? 2 : 1);
                }

                if (code)
                {
                    // Only keep indentation after the last newline: fence markers aren't tokens.
                    var spaces = gap[(line + 1)..];
                    text.Append(spaces[..Math.Min(spaces.Length, 16)]);
                }

                // Layout offsets differ from source offsets after folding soft breaks and gaps.
                var position = text.Length;
                _positions[i - first] = position;
                // The tokenizer splits unbroken strings, except for indivisible graphemes. Don't
                // feed a pathological multi-megabyte stack of combining marks to the shaper.
                if (token.Length > MaxCharacters) text.Append('\uFFFD');
                else text.Append(document.AsSpan(token));
                var length = text.Length - position;
                _lengths[i - first] = length;
                var brush = style.Colors.For(token.Kind);
                if (brush != ink)
                    (spans ??= []).Add(new(position, length, new GenericTextRunProperties(face, fontSize, foregroundBrush: brush)));
            }

            Layout = new(text.ToString(), face, fontSize, ink, textWrapping: TextWrapping.Wrap, maxWidth: width,
                lineHeight: lineHeight, letterSpacing: style.Tracking(fontSize), textStyleOverrides: spans);
            Height = Gap + Layout.Height;
            Lines = Layout.TextLines.Count;
            End = end;

            // Carry the last, possibly incomplete, line of a long paragraph into the next block.
            // Use the actual wrap chosen by Avalonia, never a cut inside a token or a hard break.
            if (!canWrap || Lines < 2 || Layout.TextLines[^2].NewLineLength != 0 || !ContinuesParagraph(document, end)) return;
            var last = Layout.TextLines[^1];
            var wrap = Array.BinarySearch(_positions, last.FirstTextSourceIndex);
            if (wrap <= 0 || last.Length > MaxCharacters / 2 || _positions.Length - wrap > MaxTokens / 2) return;
            End = first + wrap;
            Lines--;
            Height -= last.Height;
        }

        public Rect[] Bounds(int index)
        {
            if (_cachedIndex == index) return _bounds;
            var i = index - _first;
            _bounds = [.. Layout.HitTestTextRange(_positions[i], _lengths[i])];
            _cachedIndex = index;
            return _bounds;
        }

        public (double Center, double Height) WordPosition(int index)
        {
            var bounds = Bounds(index);
            if (bounds.Length == 0)
            {
                var caret = Layout.HitTestTextPosition(_positions[index - _first]);
                return (Gap + caret.Center.Y, caret.Height);
            }
            var top = bounds[0].Top;
            var bottom = bounds[^1].Bottom;
            return (Gap + (top + bottom) / 2, bottom - top);
        }

        public int? HitWord(Point point, bool nearest)
        {
            var hit = Layout.HitTestPoint(point);
            if (!nearest && !hit.IsInside) return null;
            var offset = hit.CharacterHit.FirstCharacterIndex;
            var i = Array.BinarySearch(_positions, offset);
            if (i < 0) i = ~i - 1;
            if (nearest) return _first + Math.Max(0, i);
            return i >= 0 && offset < _positions[i] + _lengths[i] ? _first + i : null;
        }
    }
}

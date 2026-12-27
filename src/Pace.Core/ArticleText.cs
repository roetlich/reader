using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using AngleSharp.Html.Parser.Tokens.Struct;
using Markdig;

namespace Pace.Core;

// Parse inert markup only. No browsing context, resource loader, script engine or web view.
internal sealed partial class ArticleText(bool fragment, CancellationToken cancellation, HashSet<string>? labels = null)
{
    private const int MaxLabels = 1024;
    private readonly List<(int Start, int Length)>? _anchors = labels is null ? null : [];
    private readonly StringBuilder _text = new();
    private readonly StringBuilder _block = new();
    private bool _hasPlainText, _pendingSpace;
    private bool _hasBody;
    private int _skipSection;

    private static HtmlParser Parser() => new(new HtmlParserOptions
    {
        SkipComments = true,
        SkipScriptText = true,
        SkipRawText = true,
        // Don't materialize unrelated metadata such as MediaWiki's per-node
        // template JSON, image sources, tooltips and tracking attributes.
        ShouldEmitAttribute = static (ref StructHtmlToken _, ReadOnlyMemory<char> name) => name.Span is
            "class" or "id" or "role" or "hidden" or "style" or "aria-hidden" or "href" or "data-footnote-ref" or
            "itemprop" or "property" or "content" or "type" or "encoding",
        DisableElementPositionTracking = true,
        MaximumDepth = 160
    });

    // A string parse runs to completion even through AngleSharp's async API.
    // On single-threaded WebAssembly use the streaming parser for large pages:
    // each refill is an opportunity to paint the progress bar or cancel.
    private sealed class BrowserInput(string html) : Stream
    {
        private long _started = Stopwatch.GetTimestamp();
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => html.Length * sizeof(char);
        public override long Position { get => _offset; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            // WASM is little-endian. Expose the existing UTF-16 characters to
            // the decoder instead of allocating another copy of the entire page.
            var bytes = MemoryMarshal.AsBytes(html.AsSpan())[_offset..];
            var count = Math.Min(bytes.Length, buffer.Length);
            bytes[..count].CopyTo(buffer);
            _offset += count;
            return count;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellation = default)
        {
            if (Stopwatch.GetElapsedTime(_started).TotalMilliseconds >= 10)
            {
                await Task.Delay(1, cancellation).ConfigureAwait(false);
                _started = Stopwatch.GetTimestamp();
            }
            return Read(buffer.Span);
        }
    }

    private static async ValueTask<IHtmlDocument> ParseAsync(string html, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsBrowser() || html.Length < 32_768) return Parser().ParseDocument(html);
        using var input = new BrowserInput(html);
        return await Parser().ParseDocumentAsync(input, HtmlStreamSourceMode.Streaming, Encoding.Unicode, cancellation)
            .ConfigureAwait(false);
    }

    public static async ValueTask<(string Text, string Title, HashSet<string>? Labels)> PageAsync(
        string html, Uri url, CancellationToken cancellation)
    {
        using var doc = await ParseAsync(html, cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        var labels = url.Host.EndsWith(".wikipedia.org", StringComparison.Ordinal)
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
        var reader = new ArticleText(false, cancellation, labels);
        var body = doc.Body ?? throw Unreadable();
        IElement root;
        if (url.Host == "plato.stanford.edu" && doc.GetElementById("main-text") is { } entry)
        {
            // The contents, publication history, bibliography and site tools are siblings.
            if (doc.GetElementById("preamble") is { } introduction) reader.Read(introduction);
            root = entry;
        }
        else if (body.ClassList.Contains("mw-parser-output")) root = body;
        else root = doc.GetElementById("mw-content-text")?.QuerySelector(".mw-parser-output") ?? ArticleRoot(body);

        // Most REST articles have a title in the head and no h1. Avoid walking
        // the entire DOM twice looking for a missing heading.
        var hasHeading = html.Contains("<h1", StringComparison.OrdinalIgnoreCase);
        var title = (hasHeading ? root.QuerySelector("h1")?.TextContent : null)
            ?? (html.Contains("og:title", StringComparison.Ordinal) ? doc.QuerySelector("meta[property='og:title']")?.GetAttribute("content") : null)
            ?? (hasHeading && root != body ? doc.QuerySelector("h1")?.TextContent : null) ?? doc.Title ?? url.Host;
        title = Prose(title).Replace(" - Wikipedia", "");
        reader.Read(root);
        var text = reader._text.ToString();
        if (!reader._hasBody || text.Length < 600 && Interstitial().IsMatch(text)) throw Unreadable();
        return (text, title.Length == 0 ? url.Host : title, labels);
    }

    private static InvalidDataException Unreadable() =>
        new("Couldn’t find a readable article on this page. Try pasting the text.");

    private static IElement ArticleRoot(IElement body)
    {
        var main = body.QuerySelector("main, [role=main]") ?? body;
        var articles = main.QuerySelectorAll("article, [itemprop=articleBody], .entry-content, .post-content, .article-body");
        if (articles.Where(IsReadingArea).MaxBy(a => a.TextContent.Length) is { } article) return article;
        if (main != body) return main;
        // Older layouts often have no semantic container. Prefer the parent with the
        // largest run of paragraphs, falling back to the body for <br>-separated essays.
        return body.QuerySelector("#content, #main, #article") ?? body.QuerySelectorAll("p")
            .GroupBy(p => p.ParentElement!)
            .Where(group => group.Count() > 1 && IsReadingArea(group.Key))
            .MaxBy(group => group.Sum(p => p.TextContent.Length))?.Key ?? body;
    }

    // Related-story cards often are real <article>s inside a sidebar. Don't start
    // the walk inside a subtree that we would have skipped when visiting its parent.
    private static bool IsReadingArea(IElement element)
    {
        for (IElement? parent = element; parent is not null; parent = parent.ParentElement)
            if (Excluded(parent)) return false;
        return true;
    }

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseYamlFrontMatter().UseTaskLists().UsePipeTables().UseFootnotes().Build();

    public static ValueTask<string> MarkdownAsync(string source, CancellationToken cancellation) =>
        FragmentAsync(Markdig.Markdown.ToHtml(source, Pipeline), cancellation);

    public static async ValueTask<string> FragmentAsync(string html, CancellationToken cancellation)
    {
        using var doc = await ParseAsync(html, cancellation).ConfigureAwait(false);
        var reader = new ArticleText(true, cancellation);
        if (doc.Body is { } body) reader.Read(body);
        return reader._text.ToString();
    }

    private void Read(IElement root)
    {
        Visit(root, false);
        Flush();
    }

    private static bool Excluded(IElement element)
    {
        if (element.LocalName is "script" or "style" or "noscript" or "template" or "iframe" or "object" or "svg" or "canvas" or
            "nav" or "header" or "footer" or "aside" or "dialog" or "form" or "button" or "select" or "textarea" or
            "audio" or "video" or "figure" or "figcaption" or "blockquote" or "del" or "s" or "img" or "map" or "details") return true;
        if (element.HasAttribute("hidden") || element.GetAttribute("aria-hidden") == "true" ||
            element.GetAttribute("role") is "navigation" or "menu" or "banner" or "contentinfo" or "complementary" or "search" ||
            element.GetAttribute("style") is { } style && Invisible().IsMatch(style)) return true;
        if (element.LocalName is "html" or "body") return false;
        if (element.LocalName == "sup" && (element.ClassList.Contains("reference") || element.TextContent.StartsWith('[') ||
            element.QuerySelector("a[href]") is not null)) return true;
        if (element.LocalName == "a" && (element.HasAttribute("data-footnote-ref") || element.GetAttribute("href") is { } href &&
            (href.StartsWith("#cite_note") || href.StartsWith("notes.html#") || href.StartsWith("#fn") ||
             href.EndsWith("Help:Pronunciation_respelling_key")))) return true;
        return element.ClassName is { } classes && Noise().IsMatch(classes) ||
            element is not IHtmlHeadingElement && element.Id is { } id && Noise().IsMatch(id);
    }

    private void Visit(IElement element, bool link)
    {
        cancellation.ThrowIfCancellationRequested();
        if (Excluded(element)) return;
        var tag = element.LocalName;
        var heading = element is IHtmlHeadingElement;
        if (heading)
        {
            var level = tag[1] - '0';
            if (level <= _skipSection) _skipSection = 0;
            var label = element.TextContent.Replace("[edit]", "").Trim();
            if (!fragment && _skipSection == 0 && EndMatter().IsMatch(label)) _skipSection = level;
            if (!fragment && level == 1 || label.Equals("Table of contents", StringComparison.OrdinalIgnoreCase)) return;
        }
        if (tag == "pre")
        {
            Flush();
            var code = element.TextContent.TrimEnd();
            if (_skipSection == 0 && code.Length > 0) AddBlock("```\n" + code + "\n```", true);
            return;
        }

        var block = heading || tag is "p" or "div" or "section" or "article" or "br" or "hr" or
            "li" or "dt" or "dd" or "tr" or "td" or "th";
        if (block) Flush();
        var anchor = tag == "a" && element.HasAttribute("href");
        var blockStart = _text.Length;
        var start = _block.Length;
        link |= anchor;
        foreach (var child in element.ChildNodes)
        {
            if (child is IElement nested) Visit(nested, link);
            else if (_skipSection == 0 && child is IText text)
            {
                var value = tag is "code" or "kbd" ? text.Data : Marks().Replace(text.Data, "");
                Append(value, link);
            }
        }
        // Capture the visible, whitespace-folded label, including inline markup. A
        // delayed space from just before the link can contribute one extra character.
        if (anchor && _anchors is { Count: < MaxLabels } && labels!.Count < MaxLabels && blockStart == _text.Length &&
            _block.Length - start is > 0 and <= PhraseGrouper.MaxCharacters + 1)
            _anchors.Add((start, _block.Length - start));
        if (block) Flush(heading);
    }

    // Collapse whitespace as we go, even across inline elements. Delaying the
    // space also handles trailing blanks and spaces left by removed citations.
    private void Append(string value, bool link)
    {
        if (!link && !_hasPlainText)
        {
            foreach (var rune in value.EnumerateRunes())
                if (Rune.IsLetterOrDigit(rune))
                {
                    _hasPlainText = true;
                    break;
                }
        }
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c)) _pendingSpace = true;
            else
            {
                if (_pendingSpace && _block.Length != 0 && c is not (',' or '.' or ';' or ':' or '!' or '?'))
                    _block.Append(' ');
                _pendingSpace = false;
                _block.Append(c);
            }
        }
    }

    private void Flush(bool heading = false)
    {
        if (_block.Length == 0) return;
        var line = _block.ToString();
        if (_anchors is { Count: > 0 })
        {
            // Commit only labels in retained prose, never link-only menus or skipped sections.
            if (!heading && _hasPlainText)
            {
                var lookup = labels!.GetAlternateLookup<ReadOnlySpan<char>>();
                foreach (var (start, length) in _anchors)
                {
                    if (labels.Count == MaxLabels) break;
                    var label = line.AsSpan(start, length).Trim();
                    if (label.Length <= PhraseGrouper.MaxCharacters && label.Count(' ') is 1 or 2) lookup.Add(label);
                }
            }
            _anchors.Clear();
        }
        if (heading && !fragment) line = HeadingNumber().Replace(line, "");
        // Link-only lists are usually navigation, contents, share tools or related pages.
        if (line.Length > 0 && (heading || _hasPlainText))
        {
            // Pronunciation guides often occupy the first or only part of a parenthesis.
            if (!fragment && line.Contains('(')) line = line.Replace("(; ", "(").Replace("(, ", "(").Replace(" ( )", "").Replace(" ()", "");
            AddBlock(line, !heading);
        }
        _block.Clear();
        _hasPlainText = false;
    }

    private void AddBlock(string line, bool body)
    {
        if (_text.Length > 0) _text.Append("\n\n");
        _text.Append(line);
        _hasBody |= body;
    }

    internal static string Prose(string value) => Whitespace().Replace(Marks().Replace(value, ""), " ").Trim();

    [GeneratedRegex("""
        (?:^|[\s_-])(?:nav|navbar|navbox|navigation|menu|sidebar|toc|contents-list|breadcrumbs?|footer|site-header|masthead|byline|
        social|sharing|share|newsletter|subscribe|cookies?|ads?|advertisement|promo|banner|comments?|related|recommended|pagination|
        toolbar|infobox|wikitable|ambox|metadata|hatnote|shortdescription|noprint|noexcerpt|editsection|references|reflist|footnotes?|bibliography|citation|
        citebacklink|quotebox|pullquote|screen-reader-text|sr-only)(?:$|[\s_-])
        """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Noise();

    [GeneratedRegex(@"display\s*:\s*none|visibility\s*:\s*hidden", RegexOptions.IgnoreCase)]
    private static partial Regex Invisible();

    [GeneratedRegex(@"^(?:\d+\.\s*)?(?:notes|citations|footnotes|see also|references(?: and further reading)?|notes and references|bibliography|further reading|external links|related (?:entries|articles|posts)|academic tools|other internet resources)$", RegexOptions.IgnoreCase)]
    private static partial Regex EndMatter();

    [GeneratedRegex(@"^(?:\d+\. |\d+(?:\.\d+)+\.? )")]
    private static partial Regex HeadingNumber();

    [GeneratedRegex(@"enable (?:javascript|cookies)|javascript (?:is )?required|verify (?:that )?you are human|sign in to (?:read|continue)|checking your browser", RegexOptions.IgnoreCase)]
    private static partial Regex Interstitial();

    // Drop typographic quotes and citation markers, keeping apostrophes inside words.
    [GeneratedRegex("""[\u00ad\u200b\ufeff"“”„‘«»‹›]|(?<!\w)['’]|['’](?!\w)|\[(?:\d{1,3}(?:[,–-]\s*\d{1,3})*|note \d+|citation needed)\]""", RegexOptions.IgnoreCase)]
    private static partial Regex Marks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

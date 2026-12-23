using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Markdig;

namespace Pace.Core;

// Parse inert markup only. No browsing context, resource loader, script engine or web view.
internal sealed partial class ArticleText(bool fragment, CancellationToken cancellation)
{
    private readonly StringBuilder _text = new();
    private readonly StringBuilder _block = new();
    private bool _hasPlainText;
    private bool _hasBody;
    private int _skipSection;

    private static IHtmlDocument Parse(string html) => new HtmlParser(new HtmlParserOptions
    {
        SkipComments = true,
        SkipScriptText = true,
        SkipRawText = true,
        DisableElementPositionTracking = true,
        MaximumDepth = 160
    }).ParseDocument(html);

    public static ReadingDocument Page(string html, Uri url, CancellationToken cancellation)
    {
        using var doc = Parse(html);
        cancellation.ThrowIfCancellationRequested();
        var reader = new ArticleText(false, cancellation);
        var body = doc.Body ?? throw Unreadable();
        IElement root;
        if (url.Host == "plato.stanford.edu" && doc.GetElementById("main-text") is { } entry)
        {
            // The contents, publication history, bibliography and site tools are siblings.
            if (doc.GetElementById("preamble") is { } introduction) reader.Read(introduction);
            root = entry;
        }
        else root = doc.QuerySelector("#mw-content-text .mw-parser-output, body.mw-parser-output") ?? ArticleRoot(body);

        var title = root.QuerySelector("h1")?.TextContent ?? doc.QuerySelector("meta[property='og:title']")?.GetAttribute("content")
            ?? doc.QuerySelector("h1")?.TextContent ?? doc.Title ?? url.Host;
        title = Prose(title).Replace(" - Wikipedia", "");
        reader.Read(root);
        var text = reader._text.ToString();
        if (!reader._hasBody || text.Length < 600 && Interstitial().IsMatch(text)) throw Unreadable();
        return ReadingDocument.Article(text, title.Length == 0 ? url.Host : title);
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

    public static string Markdown(string source, CancellationToken cancellation) =>
        Fragment(Markdig.Markdown.ToHtml(source, Pipeline), cancellation);

    public static string Fragment(string html, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var doc = Parse(html);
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
        link |= tag == "a" && element.HasAttribute("href");
        foreach (var child in element.ChildNodes)
        {
            if (child is IElement nested) Visit(nested, link);
            else if (_skipSection == 0 && child is IText text)
            {
                var value = tag is "code" or "kbd" ? text.Data : Marks().Replace(text.Data, "");
                _block.Append(value);
                if (!link && !_hasPlainText) _hasPlainText = value.EnumerateRunes().Any(Rune.IsLetterOrDigit);
            }
        }
        if (block) Flush(heading);
    }

    private void Flush(bool heading = false)
    {
        if (_block.Length == 0) return;
        var line = Whitespace().Replace(_block.ToString(), " ").Trim();
        if (heading && !fragment) line = HeadingNumber().Replace(line, "");
        // Link-only lists are usually navigation, contents, share tools or related pages.
        if (line.Length > 0 && (heading || _hasPlainText))
        {
            line = BeforePunctuation().Replace(line, "");
            // Pronunciation guides often occupy the first or only part of a parenthesis.
            if (!fragment) line = line.Replace("(; ", "(").Replace("(, ", "(").Replace(" ( )", "").Replace(" ()", "");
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

    [GeneratedRegex(@" (?=[,.;:!?])")]
    private static partial Regex BeforePunctuation();
}

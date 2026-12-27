using System.Net;
using System.Text;
using Pace.Core;

namespace Pace.Tests;

[Trait("Category", "integration")]
public sealed class LinkReaderTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static HttpResponseMessage Page(string text, string type = "text/html") =>
        new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, type) };

    [Fact]
    public async Task WikipediaReadsTheFullLocalizedArticleWithoutNavigationOrReferenceMarkers()
    {
        using var http = new HttpClient(new ResponseHandler((request, _) =>
        {
            Assert.Equal("https://fr.wikipedia.org/w/rest.php/v1/page/Fran%C3%A7ois_Truffaut/html", request.RequestUri!.AbsoluteUri);
            return Page("""
                <title>François Truffaut</title><body class="mw-parser-output">
                <div class="hatnote">Other uses</div><table class="infobox"><tr><td>Birthplace</td></tr></table>
                <section><p><b>François Truffaut</b> made <i>films</i><sup class="mw-ref reference">[1]</sup>.</p>
                <figure>Photo caption</figure><blockquote>Long quotation.</blockquote></section>
                <section><h2>Life<span class="mw-editsection">[edit]</span></h2>
                <p>His &ldquo;first&rdquo; film was a <a href="/film">success</a>.[12]</p></section>
                <section><h2 id="References">References</h2><ol><li>Source one.</li></ol></section>
                <div class="navbox">Next topic</div>
                """);
        }));
        var doc = await new LinkReader(http).OpenAsync(" https://fr.m.wikipedia.org/wiki/François_Truffaut#Life ", Cancellation);
        Assert.Equal("François Truffaut", doc.Title);
        Assert.Equal("François Truffaut made films.\n\nLife\n\nHis first film was a success.", doc.Source);
        var reader = new ReadingSession(doc);
        reader.Next();
        Assert.Equal("Life", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("His first film was a success.", doc.TextOf(reader.Sentence));
    }

    [Theory]
    [InlineData(false, "https://plato.stanford.edu/entries/freewill/")]
    [InlineData(true, "https://reader.example/pace/api/stanford/freewill")]
    public async Task StanfordKeepsThePreambleAndEntryButNotTheContentsNotesOrBibliography(bool browser, string target)
    {
        using var http = new HttpClient(new ResponseHandler((request, _) =>
        {
            Assert.Equal(target, request.RequestUri!.GetLeftPart(UriPartial.Path));
            return Page("""
                <div id="article-content"><div id="aueditable">
                <h1>Free Will</h1><div id="pubinfo">First published on Tuesday.</div>
                <div id="preamble"><p>What is ‘free will’?</p></div>
                <div id="toc"><a>Entry contents</a></div>
                <div id="main-text"><h2><a name="History">1. Early views</a></h2>
                <p>A reader’s choice isn’t simple.<sup>[<a href="notes.html#note-1">1</a>]</sup></p>
                <p>See the 2<sup>nd</sup> edition.</p></div>
                <div id="bibliography">Long reference list</div></div></div>
                """, browser ? "text/plain" : "text/html");
        }));
        var links = new LinkReader(http, browser ? new Uri("https://reader.example/pace/") : null);
        var doc = await links.OpenAsync("https://plato.stanford.edu/entries/freewill/#History", Cancellation);
        Assert.Equal("Free Will", doc.Title);
        Assert.Equal("What is free will?\n\nEarly views\n\nA reader’s choice isn’t simple.\n\nSee the 2nd edition.", doc.Source);
    }

    [Fact]
    public async Task WikipediaUsesOnlyVisibleShortLabelsFromRetainedProseAsDocumentLocalEvidence()
    {
        var gap = string.Concat(Enumerable.Repeat("a ", 600));
        var html = $"""
            <body class="mw-parser-output">
            <nav><a href="./Noise">wrong turn</a></nav>
            <p><a href="./Menu">next page</a></p>
            <p>Try <a href="./Different_Title">mass&nbsp; <em>transit</em><span hidden>noise</span></a>,
            or <a href="./Other">right of way</a>.</p>
            <p>{gap}Mass transit. A wrong turn. See next page.</p></body>
            """;
        using var http = new HttpClient(new ResponseHandler((_, _) => Page(html)));
        var links = new LinkReader(http);
        var wiki = await links.OpenAsync("https://en.wikipedia.org/wiki/Example", Cancellation);
        Assert.Equal($"Try mass transit, or right of way.\n\n{gap}Mass transit. A wrong turn. See next page.", wiki.Source);

        static IEnumerable<string> Groups(ReadingDocument doc)
        {
            var reader = new ReadingSession(doc);
            reader.Play(shortPhrases: true);
            while (reader.Playing)
            {
                if (reader.Frame.Count > 1) yield return doc.TextOf(reader.Frame);
                reader.Advance();
            }
        }

        Assert.Equal(["mass transit,", "right of way.", "Mass transit."], Groups(wiki));
        Assert.Empty(Groups(new ReadingDocument(wiki.Source, "notes")));
        Assert.Empty(Groups(await links.OpenAsync("https://example.org/article", Cancellation)));
    }

    [Fact]
    public async Task ExplicitWikipediaLinksTakePriorityOverGuessedNamesOnEitherSide()
    {
        using var http = new HttpClient(new ResponseHandler((_, _) => Page("""
            <body class="mw-parser-output">
            <p>President <a href="./Gerald_Ford">Gerald Ford</a> spoke.
            Returning <a href="./World_War_II">World War II</a> veterans came.</p>
            <p><a href="./UBS_Arena">UBS Arena</a> is next to <a href="./Example">the park</a>.
            We visited <a href="./Example">New York</a> University.</p></body>
            """)));
        var doc = await new LinkReader(http).OpenAsync("https://en.wikipedia.org/wiki/Example", Cancellation);
        var session = new ReadingSession(doc);
        session.Play(shortPhrases: true);
        var phrases = new List<string>();
        while (session.Playing)
        {
            if (session.Frame.Count > 1) phrases.Add(doc.TextOf(session.Frame));
            session.Advance();
        }
        Assert.Equal(["Gerald Ford", "World War II", "UBS Arena", "the park.", "New York"], phrases);
    }

    [Fact]
    public async Task EncyclopediaLeadsSkipPronunciationGuidesAndKeepDatesTogether()
    {
        using var http = new HttpClient(new ResponseHandler((_, _) => Page("""
            <body class="mw-parser-output"><p>Plato (<span class="IPA noexcerpt">/ˈpleɪtoʊ/</span>
            <a href="./Help:Pronunciation_respelling_key">PLAY-toh</a>; c. 428–347 B.C.E.) was a philosopher.
            He died in 347 B.C.E. His works survive.</p>
            """)));
        var doc = await new LinkReader(http).OpenAsync("https://en.wikipedia.org/wiki/Plato", Cancellation);
        var reader = new ReadingSession(doc);
        Assert.Equal("Plato (c. 428–347 B.C.E.) was a philosopher.", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("He died in 347 B.C.E.", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("His works survive.", doc.TextOf(reader.Sentence));
    }

    [Fact]
    public async Task ArticleCleanupKeepsInlineSpacingAndTitleWhileIgnoringPageMetadata()
    {
        using var http = new HttpClient(new ResponseHandler((_, _) => Page("""
            <head><meta property="og:title" content="A clear day"><title>Whole site</title></head>
            <body><main><article data-mw='{"parts":["do not read"]}'>
            <p>  We <em>found</em>&nbsp;  the <b>river</b> <sup>[10]</sup> ,
            <a href="/word" title="a detour">then</a>  the sea <span aria-hidden="true">noise</span> .  </p>
            <p><span style="visibility:hidden">icon</span> Another<span> day</span>!</p>
            <p><a href="/more">More</a></p></article></main></body>
            """)));
        var doc = await new LinkReader(http).OpenAsync("https://example.org/trip", Cancellation);
        Assert.Equal("A clear day", doc.Title);
        Assert.Equal("We found the river, then the sea.\n\nAnother day!", doc.Source);
    }

    [Fact]
    public async Task GenericPagesKeepVisibleProseAndCodeWithoutLoadingEmbeddedResources()
    {
        var requests = 0;
        using var http = new HttpClient(new ResponseHandler((request, _) =>
        {
            requests++;
            Assert.Equal("https://example.org/post", request.RequestUri!.AbsoluteUri);
            return Page("""
                <title>Site | Post</title><header><h1>Site title</h1></header>
                <main><nav>News • Home</nav><article><header><h1>Node.js</h1></header>
                <div class="layout__body reference-layout__body">
                  <p>Oil &amp; <em>water</em> don’t mix (usually);</p>
                  <p hidden>Hidden</p><span style="display: none;">Hidden</span><div class="post-share">Share</div>
                  <div class="cookie-banner">Accept all</div><div role="navigation">Previous</div>
                  <p>Keep the <a href="/details">link text</a>, not the address.</p>
                  <blockquote>Old quote.</blockquote><form>Subscribe</form><aside>Sidebar</aside>
                  <script src="/other.js">alert(1)</script><img src="/photo"><iframe src="/frame"></iframe>
                  <pre><code>var message = &quot;hello&quot;;
                return value &lt; 3;</code></pre><p>We're done.</p>
                </div></article><footer>Copyright</footer></main>
                """);
        }));
        var doc = await new LinkReader(http, new("https://reader.example/")).OpenAsync("example.org/post", Cancellation);
        Assert.Equal(1, requests);
        Assert.Equal("Node.js", doc.Title);
        var reader = new ReadingSession(doc);
        Assert.Equal(TokenKind.Text, reader.Current.Kind);
        Assert.Equal("Oil & water don’t mix (usually);", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("Keep the link text, not the address.", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal(TokenKind.Keyword, reader.Current.Kind);
        Assert.Equal("var message = \"hello\";", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("return value < 3;", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("We're done.", doc.TextOf(reader.Sentence));
        Assert.False(reader.CanGoNext);
    }

    [Theory]
    [InlineData("<div><a href='/a'>Home</a></div><table><td>A first line.<br><br>Another line.</td></table>")]
    [InlineData("<div><p>Skip me.</p></div><div><p>A first line.</p><p>Another line.</p></div>")]
    [InlineData("<main><aside><article>Related article card</article></aside><p>A first line.</p><p>Another line.</p></main>")]
    [InlineData("<div class='mw-parser-output'>Icon</div><div id='mw-content-text'><div class='mw-parser-output'><p>A first line.</p><p>Another line.</p></div></div>")]
    public async Task FallbackFindsArticleTextInLayoutsWithoutAnArticleTag(string markup)
    {
        using var http = new HttpClient(new ResponseHandler((_, _) => Page("<title>A story</title>" + markup)));
        var doc = await new LinkReader(http).OpenAsync("https://example.org", Cancellation);
        Assert.Equal("A story", doc.Title);
        Assert.Equal("A first line.\n\nAnother line.", doc.Source);
    }

    [Theory]
    [InlineData("<h1>Account</h1><nav><a>Home</a></nav><form>Sign in</form>")]
    [InlineData("<main><ul><li><a href='a'>News</a></li><li><a href='b'>Archives</a></li></ul></main>")]
    [InlineData("<div><a href='/'>Home</a> | <a href='/news'>News</a> • <a href='/about'>About</a></div>")]
    [InlineData("<div id='app'></div><script>buildArticle()</script>")]
    [InlineData("<p>Please enable JavaScript to read this story.</p>")]
    public async Task NoArticleReportsAnErrorInsteadOfReadingSiteChrome(string html)
    {
        using var http = new HttpClient(new ResponseHandler((_, _) => Page(html)));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => new LinkReader(http).OpenAsync("https://example.org", Cancellation));
        Assert.Contains("readable article", error.Message);
    }

    [Fact]
    public async Task RejectsInvalidAddressesAndCancellationBeforeRequestingAnything()
    {
        using var http = new HttpClient(new ResponseHandler((_, _) => throw new Xunit.Sdk.XunitException("Unexpected request")));
        var links = new LinkReader(http);
        foreach (var input in new[] { "not a link", "file:///story.txt", "ftp://example.org/post", "https://user@example.org/", "https://github.com/org/repo/issues" })
            await Assert.ThrowsAsync<InvalidDataException>(() => links.OpenAsync(input, Cancellation));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => links.OpenAsync("https://example.org", new(canceled: true)));
    }

    [Fact]
    public async Task RejectsBinaryOversizedAndUnavailablePagesAndExplainsBrowserRestrictions()
    {
        var large = Page("<p>Tiny</p>");
        large.Content.Headers.ContentLength = 9_000_000;
        var replies = new Queue<HttpResponseMessage>([Page("PDF", "application/pdf"), Page("\0", "text/plain"), large,
            new(HttpStatusCode.NotFound), new(HttpStatusCode.TooManyRequests)]);
        using var http = new HttpClient(new ResponseHandler((_, _) => replies.Count > 0 ? replies.Dequeue() : throw new HttpRequestException()));
        var links = new LinkReader(http, new("https://pace.example/"));
        foreach (var reason in new[] { "text file", "readable text", "too large", "not found", "Too many requests", "browser access" })
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => links.OpenAsync("https://example.org", Cancellation));
            Assert.Contains(reason, error.Message);
        }
    }

    [Theory]
    [InlineData("https://github.com/team/reader#readme", "/repos/team/reader/readme")]
    [InlineData("https://github.com/team/reader/tree/main/docs", "/repos/team/reader/readme/docs?ref=main")]
    public async Task RepositoryAndFolderLinksUseTheRenderedReadme(string link, string resource)
    {
        using var http = new HttpClient(new ResponseHandler((request, _) =>
        {
            Assert.Equal("https://api.github.com" + resource, request.RequestUri!.AbsoluteUri);
            Assert.Equal("application/vnd.github.html+json", request.Headers.Accept.ToString());
            return Page("""
                <div id="readme"><article class="markdown-body"><h1>Reader</h1>
                <a href="/actions"><img alt="Build status"></a><p>A <b>quick</b> guide.</p>
                <div class="highlight"><pre>say(&quot;hello&quot;);</pre></div></article></div>
                """, "application/vnd.github.html+json");
        }));
        var doc = await new LinkReader(http).OpenAsync(link, Cancellation);
        Assert.Equal("team/reader · README", doc.Title);
        Assert.StartsWith("Reader\n\nA quick guide.", doc.Source);
        Assert.Contains(doc.Tokens, t => t.Kind == TokenKind.String && doc.AsSpan(t) is "\"hello\"");
    }

    [Theory]
    [InlineData("https://github.com/team/reader/blob/main/README.md?plain=1")]
    [InlineData("https://raw.githubusercontent.com/team/reader/main/README.md")]
    public async Task MarkdownCleansBadgesQuotesAndFormattingWhileKeepingCode(string link)
    {
        using var http = new HttpClient(new ResponseHandler((request, _) =>
        {
            Assert.Equal("https://raw.githubusercontent.com/team/reader/main/README.md", request.RequestUri!.AbsoluteUri);
            return Page("""
                [![Build](build.png)](https://ci.example)
                # Setup
                Read **these** [notes](other.md).

                > Quoted material.

                ```cs
                var x = "Keep the quotes";
                ```
                """, "text/plain");
        }));
        var doc = await new LinkReader(http).OpenAsync(link, Cancellation);
        var reader = new ReadingSession(doc);
        Assert.Equal("Setup", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("Read these notes.", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("var x = \"Keep the quotes\";", doc.TextOf(reader.Sentence));
        Assert.Equal(TokenKind.Keyword, reader.Current.Kind);
        Assert.False(reader.CanGoNext);
    }

    [Fact]
    public async Task GitHubSourceKeepsExactLinesAcrossBranchSlashesAndEncodedPaths()
    {
        using var http = new HttpClient(new ResponseHandler((request, _) =>
        {
            Assert.Equal("https://raw.githubusercontent.com/user/project/feature/setup/A%20file.cs", request.RequestUri!.AbsoluteUri);
            return Page("// Skip\r\n    var name = \"Reader\";\r\n    return name;\r\n// End", "text/plain");
        }));
        const string url = "https://github.com/user/project/blob/feature/setup/A%20file.cs";
        var links = new LinkReader(http);
        var doc = await links.OpenAsync(url + "#L2-L3", Cancellation);
        Assert.Equal("A file.cs", doc.Title);
        Assert.Equal("    var name = \"Reader\";\n    return name;", doc.Source);
        var reader = new ReadingSession(doc);
        Assert.Equal(TokenKind.Keyword, reader.Current.Kind);
        reader.Next();
        Assert.Equal("return name;", doc.TextOf(reader.Sentence));
        Assert.Equal("    return name;", (await links.OpenAsync(url + "#L3", Cancellation)).Source);
        await Assert.ThrowsAsync<InvalidDataException>(() => links.OpenAsync(url + "#L99", Cancellation));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GitHubDiscussionsMergeCommentsAndReviewsAndOmitQuotedReplies(bool pull)
    {
        using var http = new HttpClient(new ResponseHandler((request, _) =>
        {
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            return Page(request.RequestUri.PathAndQuery switch
            {
                "/repos/org/repo/issues/8" when !pull => """{"title":"Broken link","body":"Broken **again**.","comments":1}""",
                "/repos/org/repo/pulls/8" when pull => """{"title":"Fix link","body":"A [fix](url).","comments":1,"review_comments":1}""",
                "/repos/org/repo/issues/8/comments?per_page=100" =>
                    """[{"user":{"login":"lin"},"body":"> Old message\n\nThanks!","created_at":"2025-03-01"}]""",
                "/repos/org/repo/pulls/8/comments?per_page=100" when pull =>
                    """[{"user":{"login":"kai"},"body":"Update this line.","created_at":"2025-01-01"}]""",
                "/repos/org/repo/pulls/8/reviews?per_page=100" when pull =>
                    """[{"user":{"login":"jay"},"body":"Looks good.","submitted_at":"2025-02-01"},{"body":null}]""",
                _ => throw new Xunit.Sdk.XunitException(request.RequestUri.AbsoluteUri)
            }, "application/json");
        }));
        var doc = await new LinkReader(http).OpenAsync($"https://github.com/org/repo/{(pull ? "pull" : "issues")}/8", Cancellation);
        Assert.StartsWith("org/repo #8", doc.Title);
        Assert.Equal(pull ? "Fix link\n\nA fix.\n\nkai:\nUpdate this line.\n\njay:\nLooks good.\n\nlin:\nThanks!"
            : "Broken link\n\nBroken again.\n\nlin:\nThanks!", doc.Source);
    }

    [Fact]
    public async Task LongIssueIncludesTheResolutionOnTheNextPage()
    {
        using var http = new HttpClient(new ResponseHandler((request, _) => Page(request.RequestUri!.PathAndQuery switch
        {
            "/repos/org/repo/issues/42" => """{"title":"Long thread","body":null,"comments":101}""",
            "/repos/org/repo/issues/42/comments?per_page=100" =>
                "[" + string.Join(',', Enumerable.Repeat("""{"body":"Still broken."}""", 100)) + "]",
            "/repos/org/repo/issues/42/comments?per_page=100&page=2" => """[{"body":"Fixed today!"}]""",
            _ => throw new Xunit.Sdk.XunitException(request.RequestUri.AbsoluteUri)
        }, "application/json")));
        var doc = await new LinkReader(http).OpenAsync("https://github.com/org/repo/issues/42", Cancellation);
        Assert.EndsWith("Still broken.\n\nFixed today!", doc.Source);
    }

    [Fact]
    public async Task PullRequestFilesViewIsNavigableAsADiff()
    {
        using var http = new HttpClient(new ResponseHandler((request, _) =>
        {
            Assert.Equal("application/vnd.github.diff", request.Headers.Accept.ToString());
            return Page("-old\n+new", "application/vnd.github.diff");
        }));
        var doc = await new LinkReader(http).OpenAsync("https://github.com/org/repo/pull/9/files", Cancellation);
        var reader = new ReadingSession(doc);
        Assert.Equal("-old", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("+new", doc.TextOf(reader.Sentence));
    }
}

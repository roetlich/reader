using System.Net;
using System.Text;
using Pace.Core;

namespace Pace.Tests;

[Trait("Category", "integration")]
public sealed class IntegrationTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void SettingsRoundTripAndTolerateHandEditsWithoutDestroyingMalformedFiles()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var store = new FileSettingsStore(root.FullName);
            var file = Path.Combine(root.FullName, "settings.json");
            Assert.True(store.Load().HoldToRead);
            Assert.False(store.Load().ShortPhrases);
            Assert.Contains("\"holdToRead\": true", File.ReadAllText(file));
            File.WriteAllText(file, "{\n // slower study\n \"wordsPerMinute\": 1, \"landscapeControls\": \"left\", }");
            var expected = new ReaderSettings(WordsPerMinute: 75, LandscapeControls: ControlSide.Left);
            Assert.Equal(expected, store.Load());
            File.WriteAllText(file, """{"wordsPerMinute":240}""");
            Assert.Equal(250, store.Load().WordsPerMinute);
            var next = expected with
            {
                HoldToRead = false,
                MotionCues = true,
                Font = ReaderFont.OpenDyslexic,
                WordScale = 130,
                SeamlessReading = false,
                AnalogSpeed = false,
                ShortPhrases = true
            };
            Assert.True(store.Save(next));
            Assert.Equal(next, new FileSettingsStore(root.FullName).Load());
            File.WriteAllText(file, "{broken");
            Assert.Equal(new(), store.Load());
            Assert.Equal("{broken", File.ReadAllText(file));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task FileStreamPreservesBomUnicodeAndCodeLineNavigation()
    {
        byte[] data = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("   total += 1;\r\n\r\n  // café. Deux phrases!\r\nvalue")];
        await using var stream = new MemoryStream(data);
        var reader = new ReadingSession(await ReadingDocument.FromStreamAsync(stream, "math.CS", Cancellation));
        Assert.Equal("total", reader.CurrentText.ToString());
        reader.Next();
        Assert.Equal(TokenKind.Comment, reader.Current.Kind);
        Assert.Equal("// café. Deux phrases!", reader.Document.TextOf(reader.Sentence));
        reader.Play();
        reader.Advance();
        reader.Previous();
        Assert.Equal("//", reader.CurrentText.ToString());
        reader.Previous();
        Assert.Equal(0, reader.Index);
    }

    [Fact]
    public async Task StreamReaderHandlesShortReadsAcrossMultibyteBoundaries()
    {
        const string text = "An ice cream 🍦 costs €3.\n\nCrème brûlée.";
        await using var stream = new ShortReads(Encoding.UTF8.GetBytes(text));
        var document = await ReadingDocument.FromStreamAsync(stream, "menu.txt", Cancellation);
        Assert.Equal(text, document.Source);
        var reader = new ReadingSession(document);
        reader.Next();
        Assert.Equal("Crème brûlée.", document.TextOf(reader.Sentence));
    }

    private sealed class ShortReads(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 2)], cancellationToken);
    }

    [Fact]
    public async Task MultiBufferImportsNormalizeBoundariesAndKeepSourceOffsets()
    {
        // Put CR at the end of the first buffer, then mix line separators and a
        // surrogate pair. The positions must still match a literal paste.
        var text = new string(' ', 8191) + "\r\nDr. Moon\rread it.\r\rNext\u2028line.\n\n«Café ☕» 🧭";
        await using var stream = new ShortReads(Encoding.UTF8.GetBytes(text));
        var doc = await ReadingDocument.FromStreamAsync(stream, "notes.txt", Cancellation);
        Assert.Equal(text.ReplaceLineEndings("\n"), doc.Source);
        var reader = new ReadingSession(doc);
        Assert.Equal("Dr. Moon\nread it.", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("Next\nline.", doc.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("«Café ☕» 🧭", doc.TextOf(reader.Sentence));
    }

    [Fact]
    public async Task FileLimitAppliesBeforeCrLfCompaction()
    {
        var bytes = new byte[ReadingDocument.MaxCharacters + 1];
        bytes.AsSpan().Fill((byte)' ');
        "\r\nEnd"u8.CopyTo(bytes.AsSpan(^5));
        await using var stream = new MemoryStream(bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadingDocument.FromStreamAsync(stream, "large.txt", Cancellation));
        Assert.True(stream.CanRead);
    }

    [Fact]
    public async Task BulkImportsCanResumeWithinASentenceAndWithinAFencedCodeLine()
    {
        var prose = string.Concat(Enumerable.Repeat("Avec Marie 日本語 ", 2500)) + "here.";
        var code = string.Concat(Enumerable.Repeat("parseHTTPResponse(items[i]); ", 1500)).TrimEnd();
        var source = prose + "\r\n```cs\n" + code + "\n```\nThe end.";
        var document = await ReadingDocument.FromTextAsync(source, "bulk", Cancellation);
        var reader = new ReadingSession(document);
        Assert.Equal(prose, document.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal(code, document.TextOf(reader.Sentence));
        Assert.Equal(1500, document.Tokens.Count(t => t.Kind == TokenKind.Identifier && document.AsSpan(t) is "HTTP"));
        reader.Next();
        Assert.Equal("The end.", document.TextOf(reader.Sentence));
        Assert.False(reader.CanGoNext);
    }

    [Fact]
    public async Task CancelledImportsLeaveTheFileUnreadAndDoNotReturnPartialDocuments()
    {
        var cancelled = new CancellationToken(canceled: true);
        using var stream = new MemoryStream("Some text."u8.ToArray());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadingDocument.FromStreamAsync(stream, "story.txt", cancelled));
        Assert.Equal(0, stream.Position);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadingDocument.FromTextAsync("Some text.", "text", cancelled));
    }

    [Fact]
    public async Task NonWordsAndPrecancelledLookupsNeverMakeNetworkRequests()
    {
        using var http = new HttpClient(new ResponseHandler((_, _) => throw new Xunit.Sdk.XunitException("Unexpected request")));
        var dictionary = new DictionaryLookup(http);
        var sentence = "return index >= 10;".AsMemory();
        foreach (var token in new[] { ">=", "10;", "?!", "two words", "https://example.org/" })
            Assert.Null(await dictionary.FindAsync(token, sentence, TestContext.Current.CancellationToken));
        Assert.Null(await dictionary.FindAsync("return", sentence, new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task RejectsUnreadableFiles()
    {
        foreach (byte[] invalid in new byte[][] { [], [0x20, 0x0d], [0x61, 0, 0x62], [0xc3, 0x28] })
        {
            await using var stream = new MemoryStream(invalid);
            await Assert.ThrowsAsync<InvalidDataException>(() => ReadingDocument.FromStreamAsync(stream, "broken.txt", Cancellation));
        }
    }

    [Theory]
    [InlineData("Das Haus steht an einer kleinen Straße in der Nähe meiner Schule.", "de")]
    [InlineData("La maison était située au bord de la rivière dans un petit village.", "fr")]
    [InlineData("The river flows through the trees behind the house.", "en")]
    [InlineData("El niño está leyendo un libro en la biblioteca de la escuela.", "es")]
    [InlineData("De kat slaapt op de mat naast de keuken.", "nl")]
    [InlineData("Il gatto dorme sul tappeto.", "it")]
    [InlineData("O menino está lendo um livro na escola.", "pt")]
    [InlineData("今日はよい天気です。", "ja")]
    [InlineData("我喜欢读书。", "zh")]
    [InlineData("오늘은 날씨가 맑고 좋습니다.", "ko")]
    [InlineData("Мальчик читает книгу.", "ru")]
    public void IdentifiesLanguagesFromActualEmbeddedProfiles(string text, string code) =>
        Assert.Equal(code, SentenceLanguage.Detect(text));

    [Fact]
    public async Task DictionarySendsOnlyTheWordAndInferredLanguageAndParsesTheFirstSense()
    {
        using var http = new HttpClient(new ResponseHandler((req, _) =>
        {
            Assert.Equal("https://freedictionaryapi.com/api/v1/entries/de/Haus?translations=false", req.RequestUri?.AbsoluteUri);
            return new(HttpStatusCode.OK) { Content = new StringContent("""
                {"entries":[{"partOfSpeech":"noun","senses":[{"definition":"A house."}]}],
                 "source":{"url":"https://en.wiktionary.org/wiki/Haus"}}
                """) };
        }));
        var result = await new DictionaryLookup(http).FindAsync("“Haus!”", "Das Haus steht in der Nähe der alten Schule.".AsMemory(), TestContext.Current.CancellationToken);
        Assert.Equal("A house.", result?.Meaning);
        Assert.Equal("noun", result?.PartOfSpeech);
    }

    [Fact]
    public async Task OfflineCancellationAndMalformedResponsesAreSilent()
    {
        foreach (var result in new Func<HttpRequestMessage, CancellationToken, HttpResponseMessage>[]
        {
            (_, _) => throw new HttpRequestException("offline"),
            (_, _) => throw new TaskCanceledException(),
            (_, _) => new(HttpStatusCode.NotFound),
            (_, _) => new(HttpStatusCode.OK) { Content = new StringContent("{}") },
            (_, _) => new(HttpStatusCode.OK) { Content = new StringContent("[invalid") }
        })
        {
            using var http = new HttpClient(new ResponseHandler(result));
            Assert.Null(await new DictionaryLookup(http).FindAsync("river", "We crossed the river.".AsMemory(), TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task GermanSentenceInitialWordsRetryLowercaseAfterAnEmptyResponse()
    {
        var paths = new List<string>();
        using var http = new HttpClient(new ResponseHandler((req, _) =>
        {
            paths.Add(req.RequestUri!.AbsolutePath);
            var senses = paths.Count == 1 ? "[]" : """[{"partOfSpeech":"article","senses":[{"definition":"the"}]}]""";
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"source":{"url":"https://en.wiktionary.org/wiki/die"},"entries": """ + senses + "}") };
        }));
        var result = await new DictionaryLookup(http).FindAsync("Die", "Die alte Schule liegt in der Nähe des Hauses.".AsMemory(), TestContext.Current.CancellationToken);
        Assert.Equal("the", result?.Meaning);
        Assert.Equal(["/api/v1/entries/de/Die", "/api/v1/entries/de/die"], paths);
    }
}

internal sealed class ResponseHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(respond(request, cancellationToken));
}

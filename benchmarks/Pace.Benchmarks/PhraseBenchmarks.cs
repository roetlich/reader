using BenchmarkDotNet.Attributes;
using Pace.Core;

[MemoryDiagnoser]
public class PhraseBenchmarks
{
    internal static string? Corpora => Environment.GetEnvironmentVariable("PACE_CORPORA");

    [Params("article.html", "novel.txt")] public string Input { get; set; } = null!;
    [Params(false, true)] public bool ShortPhrases { get; set; }
    private ReadingDocument _document = null!;
    private int _target, _frames, _grouped;

    [GlobalSetup]
    public async Task Setup()
    {
        var path = Path.Combine(Corpora!, Input);
        if (Input == "article.html")
        {
            using var client = new HttpClient(new Wikipedia(await File.ReadAllBytesAsync(path)));
            _document = await new LinkReader(client).OpenAsync("https://en.wikipedia.org/wiki/New_York_City");
        }
        else
        {
            await using var file = File.OpenRead(path);
            _document = await ReadingDocument.FromStreamAsync(file, Input);
        }
        _target = _document.Tokens.Count * 9 / 10;
    }

    // Each invocation pays for a fresh session. No earlier frames or warmed
    // phrase window are needed to start near the end of the book.
    [Benchmark]
    public Segment FirstGroup()
    {
        var reader = new ReadingSession(_document);
        reader.Play(ShortPhrases);
        return reader.Frame;
    }

    [Benchmark]
    public Segment LateSeek()
    {
        var reader = new ReadingSession(_document);
        reader.Seek(_target);
        reader.Play(ShortPhrases);
        return reader.Frame;
    }

    [Benchmark]
    public int AdvanceOnly()
    {
        var reader = new ReadingSession(_document);
        reader.Play(ShortPhrases);
        var frames = 0;
        var grouped = 0;
        while (reader.Playing)
        {
            frames++;
            if (reader.Frame.Count > 1) grouped += reader.Frame.Count;
            reader.Advance();
        }
        _frames = frames;
        _grouped = grouped;
        return frames;
    }

    [Benchmark]
    public long FullPlayback()
    {
        var reader = new ReadingSession(_document);
        reader.Play(ShortPhrases);
        long checksum = 0;
        while (reader.Playing)
        {
            checksum += reader.Delay(200, adaptive: true).Ticks;
            checksum += Pacing.Focus(_document.MemoryOf(reader.Frame).Span).Start.Value;
            reader.Advance();
        }
        return checksum;
    }

    [GlobalCleanup]
    public void Report()
    {
        if (_frames > 0)
            Console.WriteLine($"{Input}: {_document.Tokens.Count} tokens, {_grouped} in phrases, {_frames} frames, ShortPhrases={ShortPhrases}");
    }

    private sealed class Wikipedia(byte[] html) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = new ByteArrayContent(html);
            content.Headers.ContentType = new("text/html") { CharSet = "utf-8" };
            return Task.FromResult(new HttpResponseMessage { Content = content });
        }
    }
}

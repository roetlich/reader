using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Filters;
using BenchmarkDotNet.Running;
using Pace.Core;
using Pace.Views;

// The regular suite is self-contained. Opt in to the external corpus separately.
var config = DefaultConfig.Instance.AddFilter(new SimpleFilter(b =>
    b.Descriptor.Type != typeof(PhraseBenchmarks) || PhraseBenchmarks.Corpora is not null));
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);

[MemoryDiagnoser]
public class ReaderBenchmarks
{
    private const string Paragraph = "The trail curved through the trees, and the mountains disappeared. " +
        "We weren’t expecting anyone else to be there. “Really?”\n\n";
    private readonly string _text = string.Concat(Enumerable.Repeat(Paragraph, 1_000));
    private readonly string _code = string.Concat(Enumerable.Repeat(
        "    var newValue = ParseHTTPResponse_v2(cache[key] ?? 0.125); // local cache\n", 1_000));
    private readonly ReaderSettings _settings = new();
    private ReadingDocument _document = null!;

    [GlobalSetup]
    public void Setup() => _document = ParseText();

    [Benchmark] public ReadingDocument ParseText() => new(_text, "trail.txt");
    [Benchmark] public ReadingDocument ParseCode() => new(_code, "cache.cs");

    [Benchmark(OperationsPerInvoke = 1_000)]
    public long Playback()
    {
        var reader = new ReadingSession(_document);
        reader.Play();
        long total = 0;
        for (var i = 0; i < 1_000; i++)
        {
            total += reader.Delay(_settings).Ticks + Pacing.Focus(reader.CurrentText).Start.Value;
            if (reader.CanGoNext) total++;
            reader.Advance();
        }
        return total;
    }

    [Benchmark] public Segment PausedExcerpt() => _document.Excerpt(4_925, 108);
    [Benchmark] public string Language() => SentenceLanguage.Detect(Paragraph);

    private readonly MotionFilter _filter = new();
    [Benchmark] public float Motion() => _filter.Update(new(new(0.42f, -0.25f, 0), new(-2, 0, 1), 90), 0.033).Left.X;
}

[MemoryDiagnoser]
public class DrawingBenchmarks
{
    private readonly ReadingDocument _document = new("An unfamiliar river crossed the mountains, rushing towards civilization.", "trail");
    private readonly ReadingDocument _varied = new(string.Join(' ', Enumerable.Range(0, 256)
        .Select(i => $"word{i:D3}")), "varied");
    private FocusWord _word = null!;
    private RenderTargetBitmap _surface = null!;

    [GlobalSetup]
    public void Setup()
    {
        AppBuilder.Configure<Application>().UseSkia().WithInterFont()
            .UseHeadless(new() { UseHeadlessDrawing = false }).SetupWithoutStarting();
        _word = new FocusWord();
        _word.Measure(new(360, 112));
        _word.Arrange(new(0, 0, 360, 112));
        _surface = new(new(360, 112));
    }

    [Benchmark(OperationsPerInvoke = 9)]
    public void DrawWord() => Draw(_document);

    [Benchmark(OperationsPerInvoke = 256)]
    public void DrawVaried() => Draw(_varied);

    private void Draw(ReadingDocument document)
    {
        using var context = _surface.CreateDrawingContext();
        for (int i = 0; i < document.Tokens.Count; i++)
        {
            var token = document.Tokens[i];
            _word.Show(document.AsSpan(token).ToString(), token.Kind);
            _word.Render(context);
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _word.Clear();
        _surface.Dispose();
    }
}

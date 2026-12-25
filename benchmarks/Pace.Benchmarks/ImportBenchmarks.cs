using System.Text;
using BenchmarkDotNet.Attributes;
using Pace.Core;

[MemoryDiagnoser]
public class ImportBenchmarks
{
    private const string Notes = """
        “The fog will lift by ten,” said Dr. García, unfolding the chart. By noon we
        could barely see the bow, let alone the lights of Kōbe.

        「本日は波が高くなっておりますので、入港するまで席をお立ちにならないでください。」「あと何分？」
        The children counted the minutes until they could go back on deck.

        Zoë’s notebook lists 31 gulls, two cormorants and a single black kite.
        Mine just says “hundreds”… I’ll take her word for it.

        At 05:45 we took a sample off the end of the pier. The water was 18.6 °C,
        nearly a degree warmer than it was a week ago.

        Is the little café by the station still open? A message from the crew came
        through just as we lost the signal: “Two more coffees, please! ☕️”
        """;

    private const string Readme = """
        # Sailings
        [![Build](build.svg)](https://ci.example/sailings)

        Find **upcoming ferries** by port. See the [route map](docs/routes.md) for station codes.

        ## Quick start
        Install `Sailings` with `dotnet add package Sailings`, then query a port:

        ```cs
        using var client = new ScheduleClient();
        var trips = await client.GetDeparturesAsync("Kōbe");
        foreach (var trip in trips.Where(t => !t.IsCancelled))
            Console.WriteLine("{0:t} → {1}", trip.Departure, trip.Destination);
        ```

        ## Options
        | Setting | Default | Description |
        | --- | ---: | --- |
        | `LookAhead` | 24 | Hours of departures to request |
        | `CacheMinutes` | 5 | Reuse the last successful response |

        - Times use the **departure port’s** time zone.
        - Check [service alerts](docs/alerts.md) before travelling.
        """;

    private MemoryStream _book = null!;
    private HttpClient _client = null!;
    private LinkReader _links = null!;

    [GlobalSetup]
    public void Setup()
    {
        // Two years of varied daily entries in a BOM-marked CRLF file; the first week as a web article.
        var notes = Notes.ReplaceLineEndings("\r\n").Split("\r\n\r\n");
        var random = new Random(42);
        var book = new StringBuilder("\uFEFF");
        var week = new StringBuilder();
        for (var day = 1; day <= 730; day++)
        {
            random.Shuffle(notes);
            var entry = notes.AsSpan(0, random.Next(2, notes.Length + 1));
            book.Append($"Day {day}\r\n\r\n").AppendJoin("\r\n\r\n", entry).Append("\r\n\r\n");
            if (day <= 7)
                week.Append($"<section id='day-{day}'><h2>Day {day}</h2><p>").AppendJoin("</p><p>", entry)
                    .Append($"<sup class='reference'><a href='#fn{day}'>[{day}]</a></sup></p></section>");
        }
        var article = $"""
            <!doctype html><html lang="en"><head><title>Field notes</title><script src="/stats.js"></script></head>
            <body><nav><a href="/">Home</a></nav><main><article>
            <header><h1>A week on the Inland Sea</h1><span class="byline">By Zoë</span></header>
            <p>From our <a href="/log">ship’s log</a>: seven days of <em>wind &amp; water</em>.</p>
            <figure><img src="/sea.jpg"><figcaption>Leaving port</figcaption></figure>
            {week}
            <div class="newsletter"><button>Subscribe</button></div>
            <h2>References</h2><ol><li>Survey records</li></ol></article>
            <aside><article>Related voyages</article></aside></main><footer>Contact us</footer></body></html>
            """;
        _book = new(Encoding.UTF8.GetBytes(book.ToString()), writable: false);
        _client = new(new LocalPages(Encoding.UTF8.GetBytes(article), Encoding.UTF8.GetBytes(Readme)));
        _links = new(_client);
    }

    [Benchmark] public ReadingDocument PasteUnicode() => new(Notes, "Pasted text");

    [Benchmark]
    public ReadingDocument PasteMixedCode() => new("""
        We still send reminders for cancelled ferries. Here’s the lookup:
        var trip = sailings.FirstOrDefault(s => s.Departure > now);

        ```cs
        if (trip?.IsCancelled ?? true)
        {
            logger.LogInformation("No sailing from {Port}", port.Name);
            return; // Keep tomorrow’s reminders scheduled
        }
        await QueueReminderAsync(trip.Id, trip.Departure.AddMinutes(-15));
        ```

        Does this handle the last sailing of the day?
        """, "Pasted text");

    [Benchmark]
    public Task<ReadingDocument> OpenUtf8Book()
    {
        _book.Position = 0;
        return ReadingDocument.FromStreamAsync(_book, "logbook.txt");
    }

    [Benchmark] public Task<ReadingDocument> OpenWebArticle() => _links.OpenAsync("https://journal.example/week");

    [Benchmark]
    public Task<ReadingDocument> OpenMarkdownReadme() => _links.OpenAsync("https://github.com/crew/sailings/blob/main/README.md");

    [GlobalCleanup]
    public void Cleanup()
    {
        _book.Dispose();
        _client.Dispose();
    }

    private sealed class LocalPages(byte[] article, byte[] readme) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (bytes, type) = request.RequestUri!.Host switch
            {
                "journal.example" => (article, "text/html"),
                "raw.githubusercontent.com" => (readme, "text/plain"),
                _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
            };
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new(type);
            return Task.FromResult(new HttpResponseMessage { Content = content });
        }
    }
}

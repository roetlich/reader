#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

using System.Net;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Playwright;

// Time actual WebAssembly interactions, separately from core CPU time in PhraseBenchmarks.
if (args is not [var site, var corpora] || string.IsNullOrWhiteSpace(corpora))
    throw new ArgumentException("Supply the published wwwroot and the directory containing article.html and novel.txt.");
var article = Path.GetFullPath(Path.Combine(corpora, "article.html"));
var book = Path.GetFullPath(Path.Combine(corpora, "novel.txt"));
if (!File.Exists(article) || !File.Exists(book)) throw new FileNotFoundException("Supply both local inputs.");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = Path.GetFullPath(site) });
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
await using var host = builder.Build();
var types = new FileExtensionContentTypeProvider();
types.Mappings[".dat"] = "application/octet-stream";
host.UseDefaultFiles();
host.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = types });
await host.StartAsync();

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new()
{
    ExecutablePath = Environment.GetEnvironmentVariable("CHROMIUM_PATH"),
    Args = ["--disable-webgl"]
});
Console.WriteLine($"Chromium {browser.Version}, software canvas, phone 390 × 844 at 2.625×");
Console.WriteLine("Milliseconds, median of five warm trials (first trial discarded)");
Console.WriteLine("Input        Phrases      Open    Play   Hold at end   Resume");
foreach (var wiki in new[] { true, false })
    foreach (var grouped in new[] { false, true })
        await Measure(wiki, grouped);

async Task Measure(bool wiki, bool grouped)
{
    var page = await browser.NewPageAsync(new()
    {
        ViewportSize = new() { Width = 390, Height = 844 },
        IsMobile = true,
        HasTouch = true,
        DeviceScaleFactor = 2.625f,
        Permissions = ["clipboard-read", "clipboard-write"]
    });
    page.PageError += (_, message) => Console.Error.WriteLine(message);
    if (wiki)
        await page.RouteAsync("https://en.wikipedia.org/w/rest.php/v1/page/New_York_City/html", route => route.FulfillAsync(new()
        {
            Headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*" },
            ContentType = "text/html; charset=utf-8",
            Path = article
        }));

    await page.AddInitScriptAsync($$"""
        localStorage['pace.settings'] = JSON.stringify({definitions:false, shortPhrases:{{(grouped ? "true" : "false")}}});
        // Timestamp actual software canvas uploads rather than Playwright's later
        // response. A guide tick marks the first focused word or phrase.
        const d = devicePixelRatio;
        const ctx = () => document.querySelector('canvas.avalonia-canvas')?.getContext('2d', {willReadFrequently:true});
        window.teal = (x, y) => {
            if (!ctx()) return false;
            const [r,g,b] = ctx().getImageData(x*d,y*d,1,1).data;
            return g-r > 55 && g > b && r < 50;
        };
        window.focused = () => {
            const [r,g] = ctx().getImageData(195*d,292*d,1,1).data;
            return r-g > 100;
        };
        window.textPoint = () => {
            // Find ink on the final page, regardless of how the text wrapped.
            const x0 = Math.round(40*d), y0 = Math.round(180*d), w = Math.round(260*d);
            const data = ctx().getImageData(x0,y0,w,Math.round(300*d)).data;
            for (let i=0;i<data.length;i+=4)
                if (data[i+1]<100 && data[i+5]<120 && data[i+w*4+1]<110)
                    return [(x0 + i/4%w + 1)/d, (y0 + Math.floor(i/4/w) + 3)/d];
            throw Error('No text found after scrolling.');
        };
        let pressed = 0;
        window.times = [];
        window.startImport = () => { times.length = 0; window.openAt = performance.now(); };
        addEventListener('keydown', e => { if (e.key===' ' && !e.repeat) pressed=performance.now(); }, true);
        addEventListener('pointerdown', () => { if (times.length===2) pressed=performance.now(); }, true);
        const put = CanvasRenderingContext2D.prototype.putImageData;
        CanvasRenderingContext2D.prototype.putImageData = function(...args) {
            const result = put.apply(this,args);
            if (this.canvas.classList.contains('avalonia-canvas')) {
                const now = performance.now();
                if (window.openAt && times.length===0 && teal(119,780)) times.push(now-openAt);
                if (pressed && focused()) { times.push(now-pressed); pressed=0; }
            }
            return result;
        };
        """);
    await page.GotoAsync(host.Urls.Single());
    var times = new List<double[]>();
    for (var trial = 0; trial < 6; trial++)
    {
        await page.WaitForFunctionAsync("() => teal(65,565)");
        if (wiki)
        {
            await page.EvaluateAsync("() => navigator.clipboard.writeText('https://en.wikipedia.org/wiki/New_York_City')");
            await page.Touchscreen.TapAsync(95, 633);
            await page.WaitForFunctionAsync("() => teal(65,500)");
            await page.EvaluateAsync("() => startImport()");
            await page.Touchscreen.TapAsync(180, 510);
        }
        else
        {
            var picker = await page.RunAndWaitForFileChooserAsync(() => page.Touchscreen.TapAsync(86, 565));
            await page.EvaluateAsync("() => startImport()");
            await picker.SetFilesAsync(book);
        }
        await page.WaitForFunctionAsync("() => times.length===1");
        await page.Keyboard.DownAsync("Space");
        await page.WaitForFunctionAsync("() => times.length===2");
        await page.Keyboard.UpAsync("Space");
        await page.WaitForFunctionAsync("() => !focused()");
        await page.Mouse.MoveAsync(185, 390);
        await page.Mouse.WheelAsync(0, 1e8f);
        await page.EvaluateAsync("async () => { for (let i=0;i<4;i++) await new Promise(requestAnimationFrame); }");
        var point = await page.EvaluateAsync<float[]>("() => textPoint()");
        await page.Mouse.MoveAsync(point[0], point[1]);
        await page.Mouse.DownAsync();
        await page.WaitForFunctionAsync("() => times.length===3");
        if (!await page.EvaluateAsync<bool>("() => teal(297,67)")) throw new Exception("Expected a seek near the end.");
        await page.Mouse.UpAsync();
        await page.WaitForFunctionAsync("() => !focused()");
        await page.Keyboard.DownAsync("Space");
        await page.WaitForFunctionAsync("() => times.length===4");
        await page.Keyboard.UpAsync("Space");
        await page.WaitForFunctionAsync("() => !focused()");
        if (trial > 0) times.Add(await page.EvaluateAsync<double[]>("() => times"));
        await page.Touchscreen.TapAsync(38, 34);
    }
    double Median(int i) => times.Select(t => t[i]).Order().ElementAt(2);
    Console.WriteLine($"{(wiki ? "Wikipedia" : "Novel"),-12} {(grouped ? "on" : "off"),-10} {Median(0),7:F1} {Median(1),7:F1} {Median(2),12:F1} {Median(3),8:F1}");
    await page.CloseAsync();
}

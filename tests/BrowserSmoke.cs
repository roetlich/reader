#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

using System.Net;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Playwright;

// Exercise the trimmed WebAssembly app, JS storage, link import and native file picker without live services.
if (args is ["install"])
    return Microsoft.Playwright.Program.Main(["install", "chromium", "--only-shell"]);

var root = Path.GetFullPath(args.Single());
if (!File.Exists(Path.Combine(root, "index.html"))) throw new FileNotFoundException($"No published site under {root}.");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = root });
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
await using var host = builder.Build();
var contentTypes = new FileExtensionContentTypeProvider();
contentTypes.Mappings[".dat"] = "application/octet-stream"; // .NET ICU globalization data
// A project Pages site is mounted under /reader/. Serving nothing at / catches
// absolute URLs that work on localhost but break the deployed app.
host.Map("/reader", site =>
{
    site.UseDefaultFiles();
    site.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypes });
});
await host.StartAsync();
var siteUrl = host.Urls.Single() + "/reader/";

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new()
{
    ExecutablePath = Environment.GetEnvironmentVariable("CHROMIUM_PATH"),
    Args = ["--disable-webgl"] // deterministic software canvas, including machines with no GPU
});
var errors = new List<string>();
async Task<IPage> OpenReader(bool phone)
{
    var page = await browser.NewPageAsync(new()
    {
        ViewportSize = phone ? new() { Width = 390, Height = 844 } : new() { Width = 1000, Height = 720 },
        IsMobile = phone,
        HasTouch = phone,
        DeviceScaleFactor = phone ? 2.625f : 1.25f,
        Permissions = phone ? ["accelerometer", "gyroscope"] : ["clipboard-read", "clipboard-write"]
    });
    page.PageError += (_, error) => errors.Add(error);
    page.Response += (_, response) => { if (response.Status >= 400) Console.Error.WriteLine($"{response.Status} {response.Url}"); };
    page.Console += (_, message) =>
    {
        if (message.Type == "error" && !message.Text.Contains("render target") && !message.Text.Contains("ERR_FAILED"))
            Console.Error.WriteLine(message.Text);
    };
    await page.RouteAsync("https://freedictionaryapi.com/**", route => route.AbortAsync());
    // Exercise both the classic paused reader and the experimental page view.
    await page.AddInitScriptAsync(phone
        ? "localStorage['pace.settings'] ??= JSON.stringify({motionCues:true});"
        : "localStorage['pace.settings'] ??= JSON.stringify({seamlessReading:false,analogSpeed:false});");
    await page.AddInitScriptAsync("""
        // Probe rendered pixels at the same CSS coordinates used for clicks and taps.
        window.isTeal = (x, y) => {
            const canvas = document.querySelector('canvas.avalonia-canvas');
            if (!canvas || Math.abs(canvas.width - innerWidth * devicePixelRatio) > 1) return false;
            const ctx = canvas.getContext('2d', {willReadFrequently:true});
            const [r,g,b] = ctx.getImageData(x * devicePixelRatio, y * devicePixelRatio, 1, 1).data;
            return g-r > 55 && g > b && r < 50;
        };
        """);
    var response = await page.GotoAsync(siteUrl);
    if (response is not { Ok: true }) throw new InvalidOperationException("Could not load the published site.");
    return page;
}

var page = await OpenReader(phone: false);
await page.WaitForFunctionAsync("() => window.isTeal(340, 505)");
var dialog = await page.RunAndWaitForFileChooserAsync(() => page.Mouse.ClickAsync(400, 505));
await dialog.SetFilesAsync(new FilePayload
{
    Name = "sample.txt",
    MimeType = "text/plain",
    Buffer = "River water runs through the valley. Birds fly above the trees."u8.ToArray()
});
await page.WaitForFunctionAsync("() => window.isTeal(25, 81)");

async Task CheckWord(string word)
{
    // The request is observable even with an offline response. This checks the word actually hit on screen.
    var request = await page.RunAndWaitForRequestAsync(() => page.Mouse.ClickAsync(500, 296), "https://freedictionaryapi.com/**");
    if (new Uri(request.Url).AbsolutePath != $"/api/v1/entries/en/{word}")
        throw new InvalidOperationException($"Expected {word}, got {request.Url}");
}

await CheckWord("river");
await page.Keyboard.DownAsync("Space");
await page.WaitForFunctionAsync("() => window.isTeal(120, 81)");
await page.Keyboard.UpAsync("Space");
await CheckWord("water");
await page.Keyboard.PressAsync("ArrowRight");
await page.WaitForFunctionAsync("() => window.isTeal(575, 81)");
await CheckWord("birds");
await page.Mouse.ClickAsync(658, 596); // +25 WPM
await page.WaitForFunctionAsync("() => JSON.parse(localStorage['pace.settings']).wordsPerMinute === 225");
await page.ReloadAsync();
await page.WaitForFunctionAsync("() => window.isTeal(340, 505)");
if (!await page.EvaluateAsync<bool>("() => JSON.parse(localStorage['pace.settings']).wordsPerMinute === 225"))
    throw new InvalidOperationException("Speed was lost after a reload.");

async Task ReadLink(string url, string endpoint, string content, string type, string word)
{
    await page.RouteAsync(endpoint, route => route.FulfillAsync(new()
    {
        Headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*" },
        ContentType = type,
        Body = content
    }));
    await page.EvaluateAsync("url => navigator.clipboard.writeText(url)", url);
    await page.Mouse.ClickAsync(410, 570); // Open link
    await page.WaitForFunctionAsync("() => window.isTeal(340, 440)");
    await page.RunAndWaitForRequestAsync(() => page.Keyboard.PressAsync("Enter"), endpoint);
    await page.WaitForFunctionAsync("() => window.isTeal(25, 81)");
    await CheckWord(word);
    await page.Mouse.ClickAsync(58, 48);
    await page.WaitForFunctionAsync("() => window.isTeal(340, 505)");
}

// Put the readable text after enough markup to exercise streaming, including
// accented characters and entities that straddle input-buffer boundaries.
var navigation = string.Concat(Enumerable.Repeat("<a data-mw='{}' href='/'>Autre café &amp; rivière</a>", 1500));
await ReadLink("https://en.wikipedia.org/wiki/River", "https://en.wikipedia.org/w/rest.php/v1/page/River/html",
    $"<body class='mw-parser-output'><nav>{navigation}</nav><p>River water runs through the valley.</p>",
    "text/html", "river");
await ReadLink("https://plato.stanford.edu/entries/birds/", siteUrl + "api/stanford/birds",
    "<nav>Skip</nav><div id='main-text'><p>Birds fly above the trees.</p></div>", "text/plain", "birds");
await ReadLink("https://github.com/example/project/blob/main/README.md", "https://raw.githubusercontent.com/example/project/main/README.md",
    "> A quoted message.\n\n**River** water runs through the [valley](next.md).", "text/plain", "river");
await ReadLink("https://github.com/example/project/issues/1", "https://api.github.com/repos/example/project/issues/1",
    """{"title":"Birds fly above the trees.","body":"**River** water runs through the valley.","comments":0}""",
    "application/json", "birds");

var phone = await OpenReader(phone: true);
await phone.WaitForFunctionAsync("() => window.isTeal(45, 565)");
await phone.Touchscreen.TapAsync(285, 634); // Try a sample
await phone.WaitForFunctionAsync("() => window.isTeal(122, 780)");
await phone.Touchscreen.TapAsync(348, 784); // Next sentence
await phone.WaitForFunctionAsync("() => window.isTeal(50, 67)");
await phone.EvaluateAsync("""
    () => {
        const ctx = document.querySelector('canvas.avalonia-canvas').getContext('2d');
        const ratio = devicePixelRatio;
        window.focusedWord = () => {
            // The upper guide has a narrow orange tick, even for repeated words.
            const [r,g] = ctx.getImageData(195 * ratio, 292 * ratio, 1, 1).data;
            return r - g > 100;
        };
        window.hasCue = () => {
            const pixels = ctx.getImageData(0, 85 * ratio, 60 * ratio, 160 * ratio).data;
            for (let i = 0; i < pixels.length; i += 4) {
                const rgb = pixels[i] << 16 | pixels[i+1] << 8 | pixels[i+2];
                if (rgb === 0x76b6ab || rgb === 0x92a9d4 || rgb === 0xb39dcb || rgb === 0x92b889) return true;
            }
            return false;
        };
    }
    """);
// Hold “water.” in the second paragraph, rewind past it, then release outside
// the word. A new hold on the play button should resume at the new position.
var touch = await phone.Context.NewCDPSessionAsync(phone);
Task Contact(string type, int x = 0) => touch.SendAsync("Input.dispatchTouchEvent", new()
{
    ["type"] = type,
    ["touchPoints"] = type == "touchEnd" ? Array.Empty<object>() : new object[] { new { x, y = 239 } }
});
await Contact("touchStart", 210);
await phone.WaitForFunctionAsync("() => window.focusedWord() && window.isTeal(156, 67)");
await Contact("touchMove", 64);
await phone.WaitForFunctionAsync("() => window.focusedWord() && !window.isTeal(156, 67)");
await Contact("touchEnd");
await phone.WaitForFunctionAsync("() => !window.focusedWord() && window.isTeal(112, 67)");
if (!await phone.EvaluateAsync<bool>("() => JSON.parse(localStorage['pace.settings']).wordsPerMinute == null"))
    throw new InvalidOperationException("A temporary speed gesture overwrote the base pace.");
await phone.Keyboard.DownAsync("Space");
await phone.WaitForFunctionAsync("() => window.focusedWord()");
// Even pre-granted DeviceMotionEvent.requestPermission() resolves asynchronously
// in newer Chromium. Send readings like a sensor until the first cue is painted.
await phone.WaitForFunctionAsync("""
    () => {
        if (window.hasCue()) return true;
        window.dispatchEvent(new DeviceMotionEvent('devicemotion', {acceleration:{x:1.2, y:0, z:0}}));
        return false;
    }
    """);
await phone.Keyboard.UpAsync("Space");
await phone.WaitForFunctionAsync("() => !window.hasCue() && !window.focusedWord()");
await phone.Touchscreen.TapAsync(38, 34); // Back
await phone.WaitForFunctionAsync("() => window.isTeal(45, 565)");
if (errors.Count > 0) throw new InvalidOperationException(string.Join('\n', errors));
Console.WriteLine("WebAssembly smoke test passed: high-DPI mouse and touch, file, playback, page holds, analog rewind, motion cues, navigation, offline lookup, settings and link import.");
return 0;

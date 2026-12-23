#:sdk Microsoft.NET.Sdk.Web
#:package Microsoft.Playwright@1.66.1
#:property PublishAot=false

using System.Net;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Playwright;

// Exercise the actual trimmed WebAssembly app, JS storage and native file picker. No live dictionary required.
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
host.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypes });
await host.StartAsync();

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new()
{
    ExecutablePath = Environment.GetEnvironmentVariable("CHROMIUM_PATH"),
    Args = ["--disable-webgl"] // deterministic software canvas, including machines with no GPU
});
var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1000, Height = 720 } });
var errors = new List<string>();
page.PageError += (_, error) => errors.Add(error);
page.Response += (_, response) => { if (response.Status >= 400) Console.Error.WriteLine($"{response.Status} {response.Url}"); };
page.Console += (_, message) =>
{
    if (message.Type == "error" && !message.Text.Contains("render target") && !message.Text.Contains("ERR_FAILED"))
        Console.Error.WriteLine(message.Text);
};
await page.RouteAsync("https://freedictionaryapi.com/**", route => route.AbortAsync());
await page.AddInitScriptAsync("""
    // Use the file-input fallback supported by mobile browsers. Avalonia renders into a single canvas.
    delete window.showOpenFilePicker;
    window.isTeal = (x, y) => {
        const ctx = document.querySelector('canvas')?.getContext('2d', {willReadFrequently:true});
        if (!ctx) return false;
        const [r,g,b] = ctx.getImageData(x, y, 1, 1).data;
        return g-r > 55 && g > b && r < 50;
    };
    """);
var response = await page.GotoAsync(host.Urls.Single() + "/index.html");
if (response is not { Ok: true }) throw new InvalidOperationException("Could not load the published site.");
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
await page.Mouse.ClickAsync(658, 596); // +10 WPM
await page.WaitForFunctionAsync("() => JSON.parse(localStorage['pace.settings']).wordsPerMinute === 210");
await page.ReloadAsync();
await page.WaitForFunctionAsync("() => window.isTeal(340, 505)");
if (!await page.EvaluateAsync<bool>("() => JSON.parse(localStorage['pace.settings']).wordsPerMinute === 210"))
    throw new InvalidOperationException("Speed was lost after a reload.");
if (errors.Count > 0) throw new InvalidOperationException(string.Join('\n', errors));
Console.WriteLine("WebAssembly smoke test passed: file, offline lookup, playback, sentence jump and persisted speed.");
return 0;

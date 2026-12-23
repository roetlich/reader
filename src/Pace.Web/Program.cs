using System.Net;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.UseDefaultFiles();
app.UseRouting();
app.MapStaticAssets();

// Stanford's encyclopedia does not allow cross-origin browser reads. This route accepts
// only an entry slug, never a destination URL, and cannot follow redirects to other sites.
using var stanford = new HttpClient(new HttpClientHandler
{
    AllowAutoRedirect = false,
    UseCookies = false,
    AutomaticDecompression = DecompressionMethods.All
})
{
    BaseAddress = new("https://plato.stanford.edu/entries/"),
    MaxResponseContentBufferSize = 8 * 1024 * 1024,
    Timeout = TimeSpan.FromSeconds(15)
};
stanford.DefaultRequestHeaders.UserAgent.ParseAdd("PaceReader/1.0 (article reader)");
app.MapGet("/api/stanford/{entry}", async (string entry, HttpContext context, CancellationToken cancellation) =>
{
    if (entry.Length > 128 || !entry.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        return Results.BadRequest();
    try
    {
        var html = await stanford.GetStringAsync(entry + "/", cancellation);
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Text(html, "text/plain");
    }
    catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { return Results.NotFound(); }
    catch (HttpRequestException) { return Results.StatusCode(502); }
    catch (OperationCanceledException) { return Results.StatusCode(504); }
});
app.Run();

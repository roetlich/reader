using System.Net;
using System.Text.Json;

namespace Pace.Core;

/// <summary>Opens a public link as a local document. Only an explicit import sends a request.</summary>
public sealed partial class LinkReader(HttpClient? client = null, Uri? webBase = null)
{
    private const int MaxBytes = 8 * 1024 * 1024;
    private const string TooLarge = "This page is too large. Try pasting a shorter excerpt.";
    private static readonly HttpClient Shared = CreateClient();

    private static HttpClient CreateClient()
    {
        if (OperatingSystem.IsBrowser()) return new();
        var handler = new HttpClientHandler { UseCookies = false };
        if (handler.SupportsAutomaticDecompression)
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        return new(handler);
    }

    public static bool IsWebLink(string? text) => ParseLink(text) is not null;

    private static Uri? ParseLink(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 4096 || text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://"))
        {
            if (!text.Split('/', 2)[0].Contains('.')) return null;
            text = "https://" + text;
        }
        return Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" &&
            url.UserInfo.Length == 0 && url.Host.Length > 0 ? url : null;
    }

    public async Task<ReadingDocument> OpenAsync(string link, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var url = ParseLink(link) ?? throw new InvalidDataException("Enter a valid http:// or https:// link.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            var document = url.Host is "github.com" or "www.github.com" or "raw.githubusercontent.com"
                ? await GitHubAsync(url, timeout.Token).ConfigureAwait(false)
                : await WebPageAsync(url, timeout.Token).ConfigureAwait(false);
            timeout.Token.ThrowIfCancellationRequested();
            return document;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new InvalidDataException("The page took too long to load. Try again or paste the text.");
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new InvalidDataException(TooLarge);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new InvalidDataException(webBase is null
                ? "Couldn’t reach this page. Check the link and your connection."
                : "Couldn’t load this page. The site may block browser access. Try pasting the text.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Couldn’t read this page’s format. Try pasting the text.");
        }
    }

    private async Task<ReadingDocument> WebPageAsync(Uri url, CancellationToken cancellation)
    {
        var target = url;
        var stanford = url.Host == "plato.stanford.edu";
        if (webBase is not null && stanford && url.AbsolutePath.Trim('/').Split('/') is ["entries", var slug])
            target = new(webBase, "api/stanford/" + slug);
        else if (url.Host.EndsWith(".wikipedia.org", StringComparison.Ordinal) && url.AbsolutePath.StartsWith("/wiki/"))
        {
            // The MediaWiki REST representation contains the complete article and supports CORS.
            var host = url.Host.Replace(".m.wikipedia.org", ".wikipedia.org");
            var title = Uri.EscapeDataString(Uri.UnescapeDataString(url.AbsolutePath[6..]));
            target = new($"https://{host}/w/rest.php/v1/page/{title}/html");
        }

        var (text, type) = await FetchAsync(target, cancellation).ConfigureAwait(false);
        if (stanford || type is "text/html" or "application/xhtml+xml" || type is null && text.AsSpan().TrimStart().StartsWith("<"))
        {
            var page = await ArticleText.PageAsync(text, url, cancellation).ConfigureAwait(false);
            return await ReadingDocument.ArticleAsync(page.Text, page.Title, cancellation, page.Labels).ConfigureAwait(false);
        }
        return await TextFileAsync(url, text, type == "text/markdown", cancellation).ConfigureAwait(false);
    }

    private static async Task<ReadingDocument> TextFileAsync(Uri url, string text, bool markdown, CancellationToken cancellation)
    {
        var name = Uri.UnescapeDataString(Path.GetFileName(url.AbsolutePath));
        if (name.Length == 0) name = url.Host;
        if (markdown || Path.GetExtension(name).ToLowerInvariant() is ".md" or ".markdown" or ".mdown")
        {
            var article = await ArticleText.MarkdownAsync(text, cancellation).ConfigureAwait(false);
            return await ReadingDocument.ArticleAsync(article, name, cancellation).ConfigureAwait(false);
        }
        return await ReadingDocument.FromTextAsync(text, name, cancellation).ConfigureAwait(false);
    }

    private async Task<(string Text, string? Type)> FetchAsync(Uri target, CancellationToken cancellation, string? accept = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, target);
        if (!OperatingSystem.IsBrowser()) request.Headers.UserAgent.ParseAdd("PaceReader/1.0 (article reader)");
        if (accept is not null) request.Headers.Accept.ParseAdd(accept);
        using var response = await (client ?? Shared).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidDataException(response.StatusCode switch
            {
                HttpStatusCode.NotFound when webBase is not null && new Uri(webBase, "api/stanford/").IsBaseOf(target) =>
                    "Stanford entry unavailable. Use the Pace web host or paste the text.",
                HttpStatusCode.NotFound => "Page not found. Check the link and make sure it’s public.",
                HttpStatusCode.TooManyRequests => "Too many requests. Try again later.",
                HttpStatusCode.Forbidden when target.Host == "api.github.com" => "GitHub denied access or reached its request limit. Try again later.",
                HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => "This site doesn’t allow access. Try pasting the text.",
                _ => $"Couldn’t open this page (HTTP {(int)response.StatusCode}). Try again later."
            });

        var content = response.Content;
        var type = content.Headers.ContentType?.MediaType?.ToLowerInvariant();
        if (type is not (null or "application/xhtml+xml" or "application/json" or "application/javascript" or "application/xml") &&
            !type.StartsWith("text/") && !type.StartsWith("application/vnd.github."))
            throw new InvalidDataException("This link isn’t a web page or text file. Try pasting the text.");
        if (content.Headers.ContentLength > MaxBytes) throw new InvalidDataException(TooLarge);
        // Also bound chunked and compressed responses whose final size is unknown up front.
        await content.LoadIntoBufferAsync(MaxBytes, cancellation).ConfigureAwait(false);
        var text = await content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
        if (text.Contains('\0')) throw new InvalidDataException("This link doesn’t contain readable text.");
        return (text, type);
    }
}

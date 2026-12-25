using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pace.Core;

public sealed partial class LinkReader
{
    private async Task<ReadingDocument> GitHubAsync(Uri url, CancellationToken cancellation)
    {
        var path = url.AbsolutePath.Trim('/').Split('/');
        if (url.Host == "raw.githubusercontent.com" || path is [_, _, "blob" or "raw", _, _, ..])
        {
            // Keep the entire ref/path tail: branch names can themselves contain slashes.
            var raw = url.Host == "raw.githubusercontent.com" ? url :
                new Uri($"https://raw.githubusercontent.com/{path[0]}/{path[1]}/{string.Join('/', path[3..])}");
            var (file, _) = await FetchAsync(raw, cancellation).ConfigureAwait(false);
            return await TextFileAsync(url, SelectedLines(file, url.Fragment), false, cancellation).ConfigureAwait(false);
        }

        const string unsupported = "Use a public GitHub repository, file, issue or pull request link.";
        if (path.Length < 2) throw new InvalidDataException(unsupported);
        var repo = path[0] + "/" + path[1];
        var api = new Uri($"https://api.github.com/repos/{repo}/");
        if (path.Length == 2 || path is [_, _, "tree", _, ..])
        {
            var folder = path.Length > 4 ? "/" + string.Join('/', path[4..]) : "";
            var branch = path.Length > 3 ? "?ref=" + path[3] : "";
            var (html, _) = await FetchAsync(new(api, "readme" + folder + branch), cancellation,
                "application/vnd.github.html+json").ConfigureAwait(false);
            var article = await ArticleText.FragmentAsync(html, cancellation).ConfigureAwait(false);
            return await ReadingDocument.ArticleAsync(article, $"{repo} · README", cancellation).ConfigureAwait(false);
        }

        if (path is [_, _, "issues" or "pull", var id, ..])
        {
            var pull = path[2] == "pull";
            var parts = id.Split('.', 2);
            if (!int.TryParse(parts[0], out var number) || number <= 0) throw new InvalidDataException(unsupported);
            if (pull && (path is [_, _, _, _, "files", ..] || parts is [_, "diff" or "patch"]))
            {
                var format = parts is [_, "patch"] ? "patch" : "diff";
                var (file, _) = await FetchAsync(new(api, $"pulls/{number}"), cancellation,
                    "application/vnd.github." + format).ConfigureAwait(false);
                return await ReadingDocument.FromTextAsync(file, $"{repo} #{number}.{format}", cancellation).ConfigureAwait(false);
            }
            return await DiscussionAsync(api, repo, number, pull, cancellation).ConfigureAwait(false);
        }
        throw new InvalidDataException(unsupported);
    }

    private async Task<ReadingDocument> DiscussionAsync(Uri api, string repo, int number, bool pull, CancellationToken cancellation)
    {
        async Task<JsonDocument> GetJson(string resource)
        {
            var (text, _) = await FetchAsync(new(api, resource), cancellation, "application/vnd.github+json").ConfigureAwait(false);
            return JsonDocument.Parse(text);
        }

        using var document = await GetJson((pull ? "pulls/" : "issues/") + number).ConfigureAwait(false);
        var item = document.RootElement;
        var title = item.GetProperty("title").GetString();
        var text = new StringBuilder(ArticleText.Prose(title ?? ""));
        if (item.GetProperty("body").GetString() is { Length: > 0 } body)
            text.Append("\n\n").Append(await ArticleText.MarkdownAsync(body, cancellation).ConfigureAwait(false));

        // Conversation comments use the issues API even on PRs. Inline comments and review
        // summaries have separate feeds. Merge by timestamp instead of grouping by source.
        var replies = new List<(string? Date, string? Author, string Text)>();
        var characters = text.Length;
        async Task AddReplies(string resource, int count = int.MaxValue)
        {
            const int pageSize = 100;
            for (var page = 1; count > 0; page++)
            {
                var query = $"?per_page={pageSize}" + (page == 1 ? "" : $"&page={page}");
                using var comments = await GetJson(resource + query).ConfigureAwait(false);
                foreach (var comment in comments.RootElement.EnumerateArray())
                {
                    if (comment.GetProperty("body").GetString() is not { Length: > 0 } reply) continue;
                    characters += reply.Length;
                    if (characters > ReadingDocument.MaxCharacters) throw new InvalidDataException(TooLarge);
                    var author = comment.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object
                        ? user.GetProperty("login").GetString() : null;
                    var date = comment.TryGetProperty("created_at", out var value) || comment.TryGetProperty("submitted_at", out value)
                        ? value.GetString() : null;
                    replies.Add((date, author, reply));
                }
                // GitHub reports comment counts up front, but not the number of reviews.
                if (comments.RootElement.GetArrayLength() < pageSize) break;
                count -= pageSize;
            }
        }

        await AddReplies($"issues/{number}/comments", item.GetProperty("comments").GetInt32()).ConfigureAwait(false);
        if (pull)
        {
            await AddReplies($"pulls/{number}/comments", item.GetProperty("review_comments").GetInt32()).ConfigureAwait(false);
            await AddReplies($"pulls/{number}/reviews").ConfigureAwait(false);
        }
        foreach (var reply in replies.OrderBy(r => r.Date, StringComparer.Ordinal))
        {
            var message = await ArticleText.MarkdownAsync(reply.Text, cancellation).ConfigureAwait(false);
            if (message.Length == 0) continue;
            text.Append("\n\n");
            if (reply.Author is not null) text.Append(reply.Author).Append(":\n");
            text.Append(message);
            if (text.Length > ReadingDocument.MaxCharacters) throw new InvalidDataException(TooLarge);
        }
        return await ReadingDocument.ArticleAsync(text.ToString(), $"{repo} #{number} · {title}", cancellation).ConfigureAwait(false);
    }

    [GeneratedRegex(@"^#L(\d+)(?:-L?(\d+))?$")]
    private static partial Regex LineRange();

    private static string SelectedLines(string text, string fragment)
    {
        var match = LineRange().Match(fragment);
        if (!match.Success) return text;
        int.TryParse(match.Groups[1].Value, out var first);
        var last = first;
        if (match.Groups[2].Success) int.TryParse(match.Groups[2].Value, out last);
        text = text.ReplaceLineEndings("\n");
        var line = 0;
        var start = -1;
        foreach (var range in text.AsSpan().Split('\n'))
        {
            if (++line == first) start = range.Start.Value;
            if (line == last && start >= 0) return text[start..range.End.Value];
        }
        throw new InvalidDataException("The selected lines aren’t in this file. Try the link without the line numbers.");
    }
}

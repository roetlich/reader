using System.Text;
using System.Text.Json;

namespace Pace.Core;

public sealed record Definition(string Word, string Language, string PartOfSpeech, string Meaning, Uri Source);

public sealed class DictionaryLookup(HttpClient http)
{
    public async Task<Definition?> FindAsync(string token, ReadOnlyMemory<char> sentence, CancellationToken cancellation)
    {
        var word = token.Trim(' ', '«', '»', '“', '”', '‘', '’', '"', '\'', '(', ')', '[', ']', '{', '}', '_',
            '.', ',', ':', ';', '!', '?', '…', '—', '。', '！', '？', '¿', '¡').Replace('’', '\'');
        if (word.Length is 0 or > 80 || !word.EnumerateRunes().Any(Rune.IsLetter) ||
            word.EnumerateRunes().Any(r => !(Rune.IsLetter(r) || r.Value is '-' or '\'' ||
                Rune.GetUnicodeCategory(r) == System.Globalization.UnicodeCategory.NonSpacingMark)))
            return null;

        if (cancellation.IsCancellationRequested) return null;
        var language = SentenceLanguage.Detect(sentence.Span);
        var lower = word.ToLowerInvariant();
        if (language != "de") word = lower;
        try
        {
            var result = await FetchAsync(word, language, cancellation);
            // German nouns are capitalized, but sentence-initial articles and verbs usually aren't in the dictionary.
            return result is null && word != lower && !cancellation.IsCancellationRequested
                ? await FetchAsync(lower, language, cancellation) : result;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException
            or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private async Task<Definition?> FetchAsync(string word, string language, CancellationToken cancellation)
    {
        var url = $"https://freedictionaryapi.com/api/v1/entries/{language}/{Uri.EscapeDataString(word)}?translations=false";
        using var response = await http.GetAsync(url, cancellation);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellation),
            cancellationToken: cancellation);
        var root = result.RootElement;
        if (!Uri.TryCreate(root.GetProperty("source").GetProperty("url").GetString(), UriKind.Absolute, out var source)
            || source.Scheme != "https" || source.Host != "en.wiktionary.org") return null;

        foreach (var entry in root.GetProperty("entries").EnumerateArray())
        {
            foreach (var sense in entry.GetProperty("senses").EnumerateArray())
            {
                var meaning = sense.GetProperty("definition").GetString();
                if (!string.IsNullOrWhiteSpace(meaning))
                    return new(word, language, entry.GetProperty("partOfSpeech").GetString() ?? "", meaning, source);
            }
        }
        return null;
    }
}

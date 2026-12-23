// Regenerate with `make profiles`. Keep XML parsing and sorting off the device and out of normal builds.
using System.IO.Compression;
using System.Xml.Linq;

const string source = "https://api.nuget.org/v3-flatcontainer/ntextcat/0.3.65/ntextcat.0.3.65.nupkg";
using var http = new HttpClient();
using var package = new ZipArchive(await http.GetStreamAsync(source));
using var stream = package.GetEntry("content/Core14.profile.xml")!.Open();
var profile = XDocument.Load(stream);

// The other four languages in Core14 use distinct scripts. Store only the ranked Latin profiles.
var languages = new Dictionary<string, string>
{
    ["eng"] = "en", ["deu"] = "de", ["fra"] = "fr", ["spa"] = "es", ["ita"] = "it",
    ["nld"] = "nl", ["por"] = "pt", ["swe"] = "sv", ["nor"] = "no", ["dan"] = "da"
};
var lines = new List<string>();
foreach (var (iso3, iso2) in languages)
{
    var model = profile.Descendants("LanguageModel").Single(x => (string?)x.Element("Language")!.Attribute("ISO639-3") == iso3);
    var grams = model.Descendants("ngram")
        .GroupBy(x => x.Attribute("text")!.Value.ToLowerInvariant(), StringComparer.Ordinal)
        .Where(g => g.Key.Length is 2 or 3)
        .OrderByDescending(g => g.Sum(x => (int)x.Attribute("count")!))
        .ThenBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => g.Key);
    lines.Add($"{iso2} {string.Join(' ', grams)}");
}
await File.WriteAllTextAsync("src/Pace.Core/LanguageProfiles.txt", string.Join('\n', lines) + "\n");

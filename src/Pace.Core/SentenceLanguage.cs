namespace Pace.Core;

// The language of the entire sentence is inferred locally, including words outside the visible excerpt.
// Rank data: NTextCat Core14 (MIT). See tools/BuildProfiles.cs for the reproducible conversion.
public static class SentenceLanguage
{
    private static readonly string[] Codes;
    private static readonly Dictionary<ulong, byte[]> Weights = new(6_000);
    private const char Boundary = '_';

    static SentenceLanguage()
    {
        using var reader = new StreamReader(typeof(SentenceLanguage).Assembly.GetManifestResourceStream("LanguageProfiles.txt")!);
        var lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Codes = new string[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            Codes[i] = lines[i][..2];
            var grams = lines[i].AsSpan(3);
            var rank = 0;
            foreach (var range in grams.Split(' '))
            {
                var gram = grams[range];
                var key = gram.Length == 2 ? Pack(default, gram[0], gram[1]) : Pack(gram[0], gram[1], gram[2]);
                if (!Weights.TryGetValue(key, out var weights)) Weights[key] = weights = new byte[lines.Length];
                // Common sequences are stronger evidence. Three letters carry more information than two.
                weights[i] = (byte)Math.Round(10 * (gram.Length - 1) * (1 + Math.Log(2200d / ++rank)));
            }
        }
    }

    // Pack up to three UTF-16 units without allocating a string for every overlapping substring.
    private static ulong Pack(char a, char b, char c) => ((ulong)a << 32) | ((ulong)b << 16) | c;

    public static string Detect(ReadOnlySpan<char> sentence)
    {
        Span<int> scores = stackalloc int[Codes.Length];
        scores.Clear();
        int kana = 0, han = 0, cyrillic = 0, hangul = 0, latin = 0;
        char a = default, b = Boundary;
        for (var i = 0; i <= sentence.Length; i++)
        {
            var c = i == sentence.Length ? Boundary : sentence[i];
            switch (c)
            {
                case >= '\u3040' and <= '\u30ff': kana++; break;
                case >= '\u4e00' and <= '\u9fff': han++; break;
                case >= '\u0400' and <= '\u052f': cyrillic++; break;
                case >= '\uac00' and <= '\ud7af': hangul++; break;
                default:
                    if (char.IsLetter(c))
                    {
                        latin++;
                        c = char.ToLowerInvariant(c);
                        Add(scores, Pack(default, b, c));
                        if (a != default) Add(scores, Pack(a, b, c));
                        (a, b) = (b, c);
                        continue;
                    }
                    break;
            }
            if (a == default) continue;
            Add(scores, Pack(default, b, Boundary));
            Add(scores, Pack(a, b, Boundary));
            (a, b) = (default, Boundary);
        }
        if (kana + han > latin) return kana > 0 ? "ja" : "zh";
        if (hangul > latin) return "ko";
        if (cyrillic > latin) return "ru";
        var best = scores.IndexOf(scores.Max());
        // For short ambiguous fragments use English if its score is essentially tied.
        return scores[0] >= scores[best] * 0.95 ? "en" : Codes[best];
    }

    private static void Add(Span<int> scores, ulong gram)
    {
        if (!Weights.TryGetValue(gram, out var weights)) return;
        for (int i = 0; i < weights.Length; i++) scores[i] += weights[i];
    }
}

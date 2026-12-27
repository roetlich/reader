using Pace.Core;

namespace Pace.Tests;

[Trait("Category", "unit")]
public sealed class PhraseGroupingTests
{
    private static IEnumerable<string> Frames(ReadingDocument document)
    {
        var reader = new ReadingSession(document);
        reader.Play(shortPhrases: true);
        while (reader.Playing)
        {
            yield return document.TextOf(reader.Frame);
            reader.Advance();
        }
    }

    [Fact]
    public void NamesAndMeasurementsKeepTheirOriginalPunctuationSpellingAndSpacing()
    {
        var document = new ReadingDocument("The New York City train. We met “Ada Lovelace,” Dr. Li Wei and John F. Kennedy. " +
            "At −3.5\u202f°C, we carried 1,200 kg for 10\u00a0km. It took 2 hours.", "notes");
        Assert.Equal(["The", "New York City", "train.", "We", "met", "“Ada Lovelace,”", "Dr. Li Wei", "and", "John F. Kennedy.",
            "At", "−3.5\u202f°C,", "we", "carried", "1,200 kg", "for", "10\u00a0km.", "It", "took", "2 hours."], Frames(document));
    }

    [Theory]
    [InlineData("When Alice, Bob; Carol: Dawn. Frank! Gina? Helen… Jane")]
    [InlineData("New\nYork. New\n\nYork. New\tYork. New   York. New “York”.")]
    [InlineData("A VERY LOUD HEADING. The Moon. Elizabeth Longfellow.")]
    [InlineData("2 cats. 3 in Berlin. 5, km. 1.2.3 kg. 10\nkg. 3. 4.")]
    [InlineData("Yes yes yes yes. The way the way the way. Not now.")]
    [InlineData("fresh strawberries\ncontinued growing.")]
    [InlineData("Suddenly Pierre stood up. Again Napoleon hesitated.")]
    [InlineData("```cs\nvar place = \"New York\"; // Ada Lovelace carried 4 kg\n```\nPlain words.")]
    public void AmbiguousOrUnsafeJoinsFallBackToTheOriginalWords(string text)
    {
        var document = new ReadingDocument(text, "notes");
        Assert.Equal(document.Tokens.Select(t => document.AsSpan(t).ToString()), Frames(document));
    }

    [Fact]
    public void ARepeatedNameWinsOverACapitalizedLeadInAndDoesNotJoinTheNextCopy()
    {
        var document = new ReadingDocument("Prince Andrew paused. Suddenly Prince Andrew left. Visit New York New York.", "notes");
        Assert.Equal(["Prince Andrew", "paused.", "Suddenly", "Prince Andrew", "left.", "Visit", "New York", "New York."], Frames(document));
    }

    [Fact]
    public void ARepeatedNameSurvivesASoftWrapButNeverCrossesAParagraph()
    {
        var document = new ReadingDocument("Prince Andrew spoke. Prince\nAndrew replied. Prince\n\nAndrew left.", "novel");
        Assert.Equal(["Prince Andrew", "spoke.", "Prince\nAndrew", "replied.", "Prince", "Andrew", "left."], Frames(document));
    }

    [Fact]
    public void ANameCanContainAShortLowercaseParticle()
    {
        var document = new ReadingDocument("Ana de León met Jan van Meer and Ana de Castro.", "text");
        Assert.Equal(["Ana de León", "met", "Jan van Meer", "and", "Ana de Castro."], Frames(document));
    }

    [Fact]
    public void RepetitionMustPredictTheOtherWordInBothDirections()
    {
        var strong = new ReadingDocument("Solar wind blows. We measure solar wind, too. Red blood cells carry oxygen. " +
            "Count red blood cells.", "notes");
        Assert.Equal(["Solar wind", "blows.", "We", "measure", "solar wind,", "too.", "Red blood cells", "carry", "oxygen.",
            "Count", "red blood cells."], Frames(strong));

        foreach (var alternatives in new[] { "Solar heat. Solar panels. Solar energy.", "East wind. West wind. Cold wind." })
        {
            var weak = new ReadingDocument("Solar wind. Solar wind. Solar wind. " + alternatives, "notes");
            Assert.Equal(["Solar", "wind."], Frames(weak).Take(2));
        }
    }

    [Fact]
    public void LateSeekUsesNearbyEvidenceEvenAcrossABlockBoundaryAndForgetsDistantRepeats()
    {
        const int target = 65_535;
        var document = new ReadingDocument("ion beam. " + string.Concat(Enumerable.Repeat("a ", target - 2)) +
            "ion beam. More ion beam.", "book");
        var reader = new ReadingSession(document);
        reader.Seek(target);
        reader.Play(shortPhrases: true);
        Assert.Equal("ion beam.", document.TextOf(reader.Frame));
        reader.Seek(0);
        reader.Play(shortPhrases: true);
        Assert.Equal("ion", document.TextOf(reader.Frame));
        reader.Seek(target - 1);
        reader.Play(shortPhrases: true);
        reader.Advance();
        Assert.Equal(new Segment(target, target + 2), reader.Frame);
        reader.Advance();
        Assert.Equal("More", document.TextOf(reader.Frame));
        reader.Advance();
        Assert.Equal("ion beam.", document.TextOf(reader.Frame));
    }

    [Theory]
    [InlineData(75, true)]
    [InlineData(425, false)]
    [InlineData(750, true)]
    public void EveryFrameGetsTheExactSumOfItsWordDwellsAcrossTimingWindowsAndAtTheEnd(int speed, bool adaptive)
    {
        var document = new ReadingDocument(string.Concat(Enumerable.Repeat("the ", 31)) +
            "New York City. It was 20 °C, according to Dr. García.", "notes");
        var words = new ReadingSession(document);
        var phrases = new ReadingSession(document);
        words.Play();
        phrases.Play(shortPhrases: true);
        while (phrases.Playing)
        {
            var range = phrases.Frame;
            Assert.Equal(words.Index, range.Start);
            Assert.True(range.End <= phrases.Sentence.End);
            if (range.Start == 31) Assert.Equal(34, range.End);
            if (range.End == document.Tokens.Count) Assert.Equal("Dr. García.", document.TextOf(range));
            var expected = TimeSpan.Zero;
            for (var i = range.Start; i < range.End; i++)
            {
                Assert.Equal(i, words.Index);
                expected += words.Delay(speed, adaptive);
                words.Advance();
            }
            Assert.Equal(expected, phrases.Delay(speed, adaptive));
            phrases.Advance();
        }
        Assert.True(words.Finished && phrases.Finished);
        Assert.Equal(document.Tokens.Count - 1, phrases.Index);
        Assert.Equal("García.", document.TextOf(phrases.Frame));
        phrases.Play(shortPhrases: true);
        Assert.Equal(0, phrases.Index);
    }

    [Fact]
    public void NavigationRewindAndSettingsChangesAlwaysUseSourceWordIndices()
    {
        var document = new ReadingDocument("First. New York City. Ada Lovelace.", "notes");
        var reader = new ReadingSession(document);
        reader.Next();
        reader.Play(shortPhrases: true);
        Assert.Equal("New York City.", document.TextOf(reader.Frame));
        reader.Pause();
        Assert.Equal("New", document.TextOf(reader.Frame));
        reader.Play(shortPhrases: true);
        reader.Advance();
        Assert.Equal("Ada Lovelace.", document.TextOf(reader.Frame));
        foreach (var expected in new[] { "City.", "York", "New" })
        {
            reader.Advance(reverse: true);
            Assert.Equal(expected, document.TextOf(reader.Frame));
            Assert.Equal("New York City.", document.TextOf(reader.Sentence));
            Assert.Equal(300, reader.Delay(200, adaptive: false).TotalMilliseconds);
        }
        reader.Advance();
        Assert.Equal("York City.", document.TextOf(reader.Frame));
        reader.Seek(2);
        Assert.False(reader.Playing);
        reader.Play();
        Assert.Equal("York", document.TextOf(reader.Frame));
        reader.Previous();
        Assert.Equal(1, reader.Index);
        reader.Next();
        Assert.Equal(4, reader.Index);
        reader.Play();
        Assert.Equal("Ada", document.TextOf(reader.Frame));
    }
}

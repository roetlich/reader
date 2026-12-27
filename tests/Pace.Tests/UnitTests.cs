using System.Numerics;
using Pace.Core;

namespace Pace.Tests;

[Trait("Category", "unit")]
public sealed class UnitTests
{
    [Fact]
    public void PreviousRestartsThenStepsBackAcrossQuotedSentencesAndSoftWraps()
    {
        var document = new ReadingDocument("Dr. Rivera paid 3.14. “Is this\nreally it?”\nYes!\n\nEpilogue", "story");
        var reader = new ReadingSession(document);
        Assert.Equal("Dr. Rivera paid 3.14.", document.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("“Is this\nreally it?”", document.TextOf(reader.Sentence));
        reader.Play();
        reader.Advance();
        Assert.Equal("this", reader.CurrentText.ToString());
        reader.Previous();
        Assert.False(reader.Playing);
        Assert.Equal("“Is", reader.CurrentText.ToString());
        reader.Previous();
        Assert.Equal(0, reader.Index);
        reader.Next();
        reader.Next();
        Assert.Equal("Yes!", reader.CurrentText.ToString());
        reader.Next();
        Assert.False(reader.CanGoNext);
        Assert.Equal("Epilogue", reader.CurrentText.ToString());
    }

    [Fact]
    public void NavigationTreatsParagraphBreaksAndEastAsianClosersAsBoundaries()
    {
        var document = new ReadingDocument("Title without punctuation\r\n\r\n「今日は晴れ。」本当？！\nNext line.", "notes.txt");
        var reader = new ReadingSession(document);
        var sentences = new List<string>();
        while (true)
        {
            sentences.Add(document.TextOf(reader.Sentence));
            if (!reader.CanGoNext) break;
            reader.Next();
        }
        Assert.Equal(["Title without punctuation", "「今日は晴れ。」", "本当？！", "Next line."], sentences);
        reader.Previous();
        Assert.Equal("本当？！", reader.CurrentText.ToString());
    }

    [Fact]
    public void RepeatedAndEscapedCodeTokensKeepTheirSourcePositions()
    {
        const string line = """var label = "not // a comment: \"yes\""; label ??= label; // done""";
        var document = new ReadingDocument(line, "review.cs");
        Assert.Equal(3, document.Tokens.Count(t => document.AsSpan(t) is "label"));
        Assert.Contains(document.Tokens, t => document.AsSpan(t) is "//" && t.Kind == TokenKind.String);
        Assert.Contains(document.Tokens, t => document.AsSpan(t) is "??=" && t.Kind == TokenKind.Operator);
        Assert.Equal(TokenKind.Comment, document.Tokens[^1].Kind);
        var offset = 0;
        foreach (var token in document.Tokens)
        {
            Assert.True(line.AsSpan(offset, token.Offset - offset).IsWhiteSpace());
            offset = token.End;
        }
        Assert.Equal(line.Length, offset);
    }

    [Fact]
    public void AShortDocumentCannotAdvancePastTheEndOrLoseItsOnlyWord()
    {
        var reader = new ReadingSession(new("Alone.", "note"));
        reader.Play();
        reader.Advance();
        reader.Next();
        reader.Previous();
        Assert.True(reader.Finished);
        reader.Play();
        Assert.Equal("Alone.", reader.CurrentText.ToString());
        Assert.True(reader.Playing);
        Assert.False(reader.Finished);
    }

    [Fact]
    public void FinalWordStaysForItsFullDwellAndReplayResets()
    {
        var reader = new ReadingSession(new("One two.", "short"));
        reader.Play();
        reader.Advance();
        Assert.True(reader.Playing);
        Assert.Equal("two.", reader.CurrentText.ToString());
        reader.Advance();
        Assert.True(reader.Finished);
        Assert.False(reader.Playing);
        Assert.Equal(1, reader.Index);
        reader.Play();
        Assert.False(reader.Finished);
        Assert.Equal(0, reader.Index);
        reader.Pause();
        reader.Advance();
        Assert.Equal(0, reader.Index);
    }

    [Fact]
    public void StartingAtAnArbitraryWordAndReversingKeepsTheCorrectSentenceAndLine()
    {
        var reader = new ReadingSession(new("The river.\n```cs\nvar x = 5;\n```\nAnother beautiful day.", "notes"));
        reader.Seek(reader.Document.Tokens.Count - 2);
        Assert.Equal("beautiful", reader.CurrentText.ToString());
        Assert.Equal("Another beautiful day.", reader.Document.TextOf(reader.Sentence));
        reader.Play();
        reader.Advance(reverse: true);
        Assert.Equal("Another", reader.CurrentText.ToString());
        reader.Advance(reverse: true);
        Assert.Equal(";", reader.CurrentText.ToString());
        Assert.Equal("var x = 5;", reader.Document.TextOf(reader.Sentence));
        reader.Advance();
        Assert.Equal("Another", reader.CurrentText.ToString());
        reader.Seek(0);
        Assert.False(reader.Playing);
        reader.Play();
        reader.Advance(reverse: true);
        Assert.Equal(0, reader.Index);
        Assert.False(reader.Finished);
        reader.Advance();
        Assert.Equal("river.", reader.CurrentText.ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Seek(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Seek(reader.Document.Tokens.Count));
        Assert.Equal(1, reader.Index);
    }

    [Fact]
    public void ExcerptsRetainTheCurrentWordAndNeverLeakTheNextSentence()
    {
        var document = new ReadingDocument("Before. One two three four five six seven eight. After.", "text");
        for (var i = 1; i <= 8; i++)
        {
            var visible = document.Excerpt(i, 16);
            Assert.InRange(i, visible.Start, visible.End - 1);
            Assert.InRange(visible.Start, 1, 8);
            Assert.InRange(visible.End, 2, 9);
            Assert.InRange(document.TextOf(visible).Length, 7, 16);
        }
        Assert.Equal("three", document.TextOf(document.Excerpt(3, 2)));
    }

    [Fact]
    public void PastedProseAndCodeHaveIndependentBoundariesAndOriginalOffsets()
    {
        var document = new ReadingDocument("Think (again) carefully.\nvar parseHTTPResponse_v2 = 4.25;\n\n" +
            "```js\n  if (x !== null) return \"hello world\"; // test\n```\nAnother thought!", "pasted");
        var reader = new ReadingSession(document);
        Assert.Equal("Think (again) carefully.", document.TextOf(reader.Sentence));
        reader.Next();
        Assert.Equal("var parseHTTPResponse_v2 = 4.25;", document.TextOf(reader.Sentence));
        var pieces = document.Tokens.Skip(reader.Index).Take(8).Select(t => document.AsSpan(t).ToString());
        Assert.Equal(["var", "parse", "HTTP", "Response", "_v2", "=", "4.25", ";"], pieces);
        reader.Next();
        Assert.Equal("if (x !== null) return \"hello world\"; // test", document.TextOf(reader.Sentence));
        Assert.Contains(document.Tokens, token => token.Kind == TokenKind.Operator && document.AsSpan(token) is "!==");
        Assert.Contains(document.Tokens, token => token.Kind == TokenKind.String && document.AsSpan(token) is "world\"");
        reader.Next();
        Assert.Equal("Another thought!", document.TextOf(reader.Sentence));
        reader.Previous();
        Assert.Equal(TokenKind.Keyword, reader.Current.Kind);
        Assert.Equal("if", reader.CurrentText.ToString());
    }

    [Theory]
    [InlineData("“river,”", "v")]
    [InlineData("aa\u0301a", "a\u0301")]
    [InlineData("👩‍🚀", "👩‍🚀")]
    [InlineData("coöperate", "p")]
    [InlineData("New York", "Y")]
    [InlineData("Dr. Li", "L")]
    [InlineData("3\u202f°C", "C")]
    [InlineData("New Y\u0301ork", "Y\u0301")]
    [InlineData("👋my", "m")]
    [InlineData("→", "→")]
    public void AnchorAlwaysSelectsAnIntactTextElement(string text, string expected) =>
        Assert.Equal(expected, text[Pacing.Focus(text)]);

    [Fact]
    public void AdaptiveTimingFollowsPublishedExampleAndDoesNotDiscountNegationOrCode()
    {
        var session = new ReadingSession(new("The river, not philosophy.", "sentence"));
        var settings = new ReaderSettings();
        session.Play();
        foreach (var milliseconds in new[] { 255, 299, 271, 375 })
        {
            Assert.Equal(milliseconds, session.Delay(settings).TotalMilliseconds, 3);
            Assert.Equal(300, session.Delay(settings with { AdaptiveTiming = false }).TotalMilliseconds);
            session.Advance();
        }
        foreach (var item in new[] { "no", "never", "isn’t", "nicht", "pas", "or" })
            Assert.True(Pacing.Duration(item, TokenKind.Text, false, settings).TotalMilliseconds >= 300);
        Assert.Equal(300, Pacing.Duration("a", TokenKind.Identifier, false, settings).TotalMilliseconds);
        Assert.Equal(300, Pacing.Duration("!=", TokenKind.Operator, false, settings).TotalMilliseconds);
        Assert.True(Pacing.Duration("(", TokenKind.Operator, false, settings).TotalMilliseconds < 300);
    }

    [Theory]
    [InlineData(75)]
    [InlineData(200)]
    [InlineData(425)]
    [InlineData(750)]
    public void AdaptiveAverageIncludesPausesAcrossProseCodeAndPartialWindows(int speed)
    {
        var source = string.Concat(Enumerable.Repeat("The birds, extraordinary birds! We can’t miss them.\n\n", 11)) +
            "```cs\nif (first != last)\n  return last;\n```\nDone.";
        var reader = new ReadingSession(new(source, "study"));
        var settings = new ReaderSettings(WordsPerMinute: speed);
        reader.Play();
        var delays = new List<double>();
        while (reader.Playing)
        {
            delays.Add(reader.Delay(settings).TotalMilliseconds);
            reader.Advance();
        }
        Assert.Equal(reader.Document.Tokens.Count, delays.Count);
        Assert.True(delays.Min() > 0);
        Assert.True(delays[0] < delays[1] && delays[1] < delays[3]);
        Assert.InRange(Math.Abs(delays.Average() - 60_000d / speed), 0, 0.02);
    }

    [Fact]
    public void ChangingSpeedOrRewindingRebalancesTheSameWordsWithoutAccumulatingTime()
    {
        var reader = new ReadingSession(new("The river, not philosophy. Another thought.", "text"));
        var normal = new ReaderSettings();
        var original = reader.Delay(normal);
        var fast = normal with { WordsPerMinute = 750 };
        Assert.True(reader.Delay(fast) < original);
        Assert.Equal(TimeSpan.FromMilliseconds(80), reader.Delay(fast with { AdaptiveTiming = false }));
        reader.Next();
        reader.Previous();
        Assert.Equal(original, reader.Delay(normal));
        Assert.Equal(750, (normal with { WordsPerMinute = 999 }).Validated().WordsPerMinute);
    }

    [Fact]
    public void AStrongBoundaryReplacesRatherThanStacksWithAWeakOne()
    {
        var slow = new ReaderSettings(WordsPerMinute: 75);
        var fast = new ReaderSettings(WordsPerMinute: 400);
        Assert.Equal(920, Pacing.Duration("end,", TokenKind.Text, true, slow).TotalMilliseconds);
        Assert.Equal(200, Pacing.Duration("end,", TokenKind.Text, true, fast).TotalMilliseconds);
        Assert.Equal(170, Pacing.Duration("end,", TokenKind.Text, false, fast).TotalMilliseconds);
    }

    [Fact]
    public void UnicodeWhitespaceCjkPunctuationAndIdentifierRunsRetainTheirTextAndKinds()
    {
        var doc = new ReadingDocument("One\u00a0two\u2003three. 「まだ？！」次。\nreturn totalHTTP2Count__v3\n// Hello。次！", "Pasted text");
        Assert.Equal(["One", "two", "three.", "「まだ？！」", "次。", "return", "total", "HTTP2", "Count", "__v3", "//", "Hello。", "次！"],
            doc.Tokens.Select(t => doc.AsSpan(t).ToString()));
        Assert.Equal(TokenKind.Keyword, doc.Tokens[5].Kind);
        Assert.Equal("return totalHTTP2Count__v3", doc.TextOf(doc.SegmentAt(9)));
        Assert.Equal("// Hello。次！", doc.TextOf(doc.SegmentAt(11)));
        Assert.Equal(TokenKind.Comment, doc.Tokens[^1].Kind);
    }

    [Fact]
    public void SingleGraphemeLengthsAndOffsetsCanExceedSixteenBits()
    {
        var grapheme = "a" + new string('\u0301', 70_000);
        var doc = new ReadingDocument(grapheme + " next.", "text");
        Assert.Equal(2, doc.Tokens.Count);
        Assert.Equal(grapheme, doc.AsSpan(doc.Tokens[0]).ToString());
        Assert.Equal("next.", doc.AsSpan(doc.Tokens[1]).ToString());
    }

    [Fact]
    public void VeryLongTokensNeverLoseACharacterOrSplitAGrapheme()
    {
        var text = new string('a', 31) + "👩‍🚀" + new string('b', 200);
        var document = new ReadingDocument(text, "pasted");
        Assert.EndsWith("👩‍🚀", document.AsSpan(document.Tokens[0]).ToString());
        Assert.Equal(text, string.Concat(document.Tokens.Select(t => document.AsSpan(t).ToString())));
        Assert.Equal(text, document.TextOf(document.SegmentAt(2)));
    }

    [Fact]
    public void PeripheralMotionCompensatesForRotationAndSettlesBackToRest()
    {
        var filter = new MotionFilter();
        var turn = filter.Update(new(new(0, 1, 0), Vector3.Zero, 0), 0.1);
        Assert.True(turn.Left.X > 0 && turn.Left == turn.Right);
        var landscape = new MotionFilter().Update(new(new(1, 0, 0), Vector3.Zero, 90), 0.1);
        Assert.Equal(turn, landscape);

        var braking = new MotionFilter().Update(new(Vector3.Zero, new(0, -2, 0), 0), 0.1);
        Assert.True(braking.Left.Y < 0);
        var roll = filter.Update(new(new(0, 0, 30), Vector3.Zero, 0), 0.5);
        Assert.True(roll.Left.Y < 0 && roll.Right.Y > 0);
        Assert.InRange(roll.Right.Length(), 15.9f, 16);
        var rest = filter.Update(new(new(0, 0.001f, 0), Vector3.Zero, 0), 0.8);
        Assert.InRange(rest.Left.Length(), 0, 0.01f);
    }

    [Fact]
    public void GentleTravelProducesCoherentMotionAtDifferentSensorRatesAndIgnoresNoise()
    {
        var filter = new MotionFilter();
        Assert.Equal(Vector2.Zero, filter.Update(new(default, new(0.08f, 0, 0), 0), 1).Left);
        var turn = new MotionSample(default, new(1, 0, 0), 0);
        var first = filter.Update(turn, 0.02);
        Assert.InRange(first.Left.X, -1.4f, -1.3f);
        var next = filter.Update(turn, 0.02);
        var slowerSensor = new MotionFilter().Update(turn, 0.04);
        Assert.Equal(slowerSensor.Left.X, next.Left.X, 4);
        var steady = filter.Update(turn, 0.7);
        Assert.Equal(steady.Left, steady.Right);
        Assert.InRange(steady.Left.X, -6, -5.99f);
        filter.Reset();
        var rotated = filter.Update(turn with { ScreenDegrees = 180 }, 0.02);
        Assert.Equal(-first.Left, rotated.Left);
    }
}

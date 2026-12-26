using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Pace.Core;
using Pace.Views;

namespace Pace.Tests;

[Trait("Category", "integration")]
public sealed class PassageViewTests
{
    [AvaloniaFact]
    public void SoftBreaksParagraphsAndFencedCodeRetainTheOriginalTokenIndices()
    {
        var document = new ReadingDocument("Cafe\u0301\n  water 🌊 and some more words than can fit on a phone.\n\n" +
            "Another paragraph.\n```cs\nvar label = 4.25;\n    return parseHTTPResponse_v2;\n```\nBack to prose.", "notes");
        using var app = new PassageWindow(document, 330, 620);
        var view = app.View;
        int Index(string word) => Enumerable.Range(0, document.Tokens.Count)
            .Single(i => document.AsSpan(document.Tokens[i]).SequenceEqual(word));

        Assert.Equal(app.Word(0).Top, app.Word(1).Top);
        Assert.True(app.Word(Index("phone.")).Top > app.Word(1).Top);
        var paragraph = app.Word(Index("Another"));
        Assert.True(paragraph.Top > app.Word(Index("phone.")).Bottom);
        Assert.Null(view.HitWord(new(paragraph.Center.X, paragraph.Top - 6)));
        Assert.Null(view.HitWord(new(2, paragraph.Center.Y)));
        Assert.Null(view.HitWord(new((app.Word(0).Right + app.Word(1).Left) / 2, app.Word(0).Center.Y)));

        var keyword = Index("return");
        view.ShowPosition(keyword);
        Assert.True(app.Word(keyword).Left > app.Word(Index("var")).Left);
        Assert.True(app.Word(Index("HTTP")).Left >= app.Word(Index("parse")).Right - 0.01);
        for (var i = 0; i < document.Tokens.Count; i++) app.Word(i);
        app.AssertPainted(keyword, ReadingPalette.Day.Selection);
        app.AssertPainted(keyword, ReadingPalette.Day.For(TokenKind.Keyword));

        view.ApplySettings(new(Font: ReaderFont.Lexend, SentenceScale: 125, DarkTheme: true, WideSpacing: true));
        app.AssertPainted(keyword, ReadingPalette.Night.Selection);
        app.AssertPainted(keyword, ReadingPalette.Night.For(TokenKind.Keyword));
        Assert.True(app.Word(keyword).Height > paragraph.Height);
    }

    [AvaloniaFact]
    public void WheelTouchAndMouseDragScrollWhileANearbySelectionKeepsItsPlace()
    {
        var document = new ReadingDocument(string.Concat(Enumerable.Repeat("Here the river bends and the trees grow tall. ", 150)), "river");
        using var app = new PassageWindow(document, 360, 320);
        var view = app.View;
        var window = app.Window;
        var start = new Point(140, 245);
        var end = new Point(140, 130);
        var original = app.Word(30);
        window.MouseWheel(start, new(0, -1));
        Assert.Null(view.WordBounds(0));
        var scrolled = app.Word(30);
        Assert.True(scrolled.Top < original.Top);
        view.ShowPosition(30);
        Assert.Equal(scrolled, app.Word(30));
        app.AssertPainted(30, ReadingPalette.Day.Selection);

        using var finger = window.TouchBegin(start);
        window.TouchMove(finger, end);
        window.TouchEnd(finger, end);
        var afterTouch = view.Offset.Y;
        Assert.True(afterTouch > 120);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        Assert.True(view.Offset.Y > afterTouch + 90);
        Assert.Null(view.WordBounds(30));
        view.ShowPosition(30);
        app.AssertPainted(30, ReadingPalette.Day.Selection);
    }

    [AvaloniaFact]
    public async Task JumpingAfterAFlickKeepsTheNewPosition()
    {
        var document = new ReadingDocument(string.Concat(Enumerable.Repeat("A small wave rolled in. ", 300)), "waves");
        using var app = new PassageWindow(document, 360, 420);
        using var finger = app.Window.TouchBegin(new(150, 350));
        for (var i = 1; i <= 4; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            app.Window.TouchMove(finger, new(150, 350 - i * 65));
        }
        app.Window.TouchEnd(finger, new(150, 90));
        Assert.Null(app.View.WordBounds(0));
        app.View.ShowPosition(0);
        await Task.Delay(80, TestContext.Current.CancellationToken);
        app.AssertPainted(0, ReadingPalette.Day.Selection);
        Assert.Equal(0, app.View.Offset.Y);
    }

    [AvaloniaFact]
    public void LateSeekZoomResizeAndReplacementWorkInOneLongSoftWrappedParagraph()
    {
        var text = string.Concat(Enumerable.Repeat("The café\nopens early. Softly comes the morning. ", 50_000));
        var document = new ReadingDocument(text + "An unmistakable\nlandmark. " + text[..8192], "book");
        var target = document.Tokens.Count - 1;
        while (!document.AsSpan(document.Tokens[target]).SequenceEqual("landmark.")) target--;
        using var app = new PassageWindow(document, 364, 440, target);
        var view = app.View;
        Assert.Null(view.WordBounds(0));
        app.AssertPainted(target, ReadingPalette.Day.Selection);
        var before = app.Word(target);
        for (var i = target - 12; i < target + 12; i++) app.Word(i);
        view.ApplySettings(new(Font: ReaderFont.OpenDyslexic, WideSpacing: true, SentenceScale: 150));
        app.Window.Width = 620;
        app.AssertPainted(target, ReadingPalette.Day.Selection);
        Assert.True(app.Word(target).Height > before.Height);

        view.ScrollToEnd();
        app.Word(document.Tokens.Count - 1);
        view.ScrollToHome();
        app.Word(0);
        view.ShowPosition(target);
        var stale = app.Word(target);
        view.Load(null);
        Assert.Null(view.HitWord(stale.Center));
        Assert.Null(view.WordBounds(target));
        Assert.Equal(0, view.Offset.Y);
        view.Load(new("Replacement text", "next"));
        app.Word(1);
        Assert.Null(view.WordBounds(target));
    }

    [AvaloniaFact]
    public void EveryWrappedPieceOfTheSelectedWordCanBeHit()
    {
        var document = new ReadingDocument(new string('W', 32) + " end", "long");
        using var app = new PassageWindow(document, 228, 300);
        var first = app.Word(0);
        var last = app.Word(1);
        Assert.True(last.Top >= first.Height * 2);
        for (var y = first.Center.Y; y < last.Top; y += first.Height)
            Assert.Equal(0, app.View.HitWord(new(first.Left + 5, y)));
    }

    [AvaloniaFact]
    public void LongParagraphKeepsWrappingAcrossSuccessiveScreens()
    {
        var document = new ReadingDocument(string.Concat(Enumerable.Repeat("water\n", 550)), "soft breaks");
        using var app = new PassageWindow(document, 306, 320);
        var first = app.Word(0);
        var perLine = 1;
        while (app.Word(perLine).Top == first.Top) perLine++;
        for (var start = 0; start + perLine <= document.Tokens.Count; start += 4 * perLine)
        {
            app.View.ShowPosition(start);
            var left = app.Word(start);
            Assert.Equal(first.Left, left.Left, 2);
            Assert.Equal(left.Top, app.Word(start + perLine - 1).Top);
        }
    }

    [AvaloniaFact]
    public void MixedScriptAndAdjacentTokensRoundTripAfterReflow()
    {
        var document = new ReadingDocument("微風。次。 Cafe\u0301 👩‍🚀 salut 🌳 שלום עולם more English\n\n" +
            "مرحبا بالعالم! on the way home.\n```\n    var message = \"hello 世界\"; // שלום\n```", "languages");
        using var app = new PassageWindow(document, 354, 650);
        for (var i = 0; i < document.Tokens.Count; i++) app.Word(i);
        app.View.ApplySettings(new(WideSpacing: true, SentenceScale: 125));
        for (var i = 0; i < document.Tokens.Count; i++) app.Word(i);
    }

    [AvaloniaFact]
    public void ScrollingUpIntoUnmeasuredSourceKeepsTheLineUnderThePointer()
    {
        var document = new ReadingDocument(string.Join('\n', Enumerable.Range(0, 2400).Select(i => $"line{i:D4}")), "file.cs");
        var index = 2200;
        using var app = new PassageWindow(document, 360, 340, index);
        var middle = app.Word(index);
        var lines = (int)Math.Round(3 * app.View.SmallChange.Height / middle.Height);
        for (var i = 0; i < 66; i++)
        {
            var before = app.View.Offset.Y;
            app.Window.MouseWheel(middle.Center, new(0, 3));
            index -= lines;
            Assert.Equal(index, app.View.HitWord(middle.Center));
            Assert.True(app.View.Offset.Y < before);
        }
        app.View.ShowPosition(index);
        app.AssertPainted(index, ReadingPalette.Day.Selection);
    }

    private sealed class PassageWindow : IDisposable
    {
        public Window Window { get; }
        public PassageView View { get; } = new();

        public PassageWindow(ReadingDocument document, int width, int height, int index = 0)
        {
            View.Load(document);
            View.ShowPosition(index);
            Window = new() { Width = width, Height = height, Content = View };
            Window.Show();
        }

        public Rect Word(int index)
        {
            var bounds = Assert.IsType<Rect>(View.WordBounds(index));
            Assert.Equal(index, View.HitWord(bounds.Center));
            return bounds;
        }

        // Assert against actual pixels, independently of the layout's hit-test API.
        public void AssertPainted(int index, IBrush brush)
        {
            using var frame = Window.CaptureRenderedFrame()!;
            using var pixels = frame.Lock();
            var color = Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
            var red = pixels.Format == PixelFormat.Rgba8888 ? 0 : 2;
            var area = Word(index);
            var row = new byte[pixels.RowBytes];
            for (var y = (int)area.Top; y < area.Bottom; y++)
            {
                Marshal.Copy(pixels.Address + pixels.RowBytes * y, row, 0, row.Length);
                for (var x = (int)area.Left; x < area.Right; x++)
                    if (row[x * 4 + red] == color.R && row[x * 4 + 1] == color.G && row[x * 4 + 2 - red] == color.B) return;
            }
            Assert.Fail($"Missing {color} in word {index} at {area}");
        }

        public void Dispose() => Window.Close();
    }
}

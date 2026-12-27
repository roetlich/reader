using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Pace.Core;
using Pace.Views;

namespace Pace.Tests;

[Trait("Category", "integration")]
public sealed class FocusWordRenderingTests
{
    [AvaloniaTheory]
    [InlineData(ReaderFont.Inter, 580, 144, 100, false, true)]
    [InlineData(ReaderFont.Inter, 568, 160, 300, false, true)]
    [InlineData(ReaderFont.Lexend, 908, 288, 300, true, true)]
    [InlineData(ReaderFont.OpenDyslexic, 288, 112, 150, true, true)]
    [InlineData(ReaderFont.OpenDyslexic, 680, 288, 300, false, false)]
    public void SharedLettersStayPutWhenAscendersAndDescendersChange(ReaderFont font, int width, int height,
        int zoom, bool wide, bool highlight)
    {
        var word = new FocusWord { BaseFontSize = width < 500 ? 55 : 70, Typography = new(font, zoom, highlight, wide, false) };
        var window = new Window { Width = width, Height = height, Content = word, Background = ReadingPalette.Day.Paper };
        window.Show();
        try
        {
            Rect[] RenderLetters(string text)
            {
                word.Show(text);
                using var frame = window.CaptureRenderedFrame()!;
                var letters = LetterBounds(frame);
                Assert.Equal(4, letters.Length);
                return letters;
            }

            var original = RenderLetters("oool");
            Assert.Equal(original[..3], RenderLetters("ooog")[..3]);
            // The second letter is the focus. Its height and depth must not lift or
            // lower its neighbors, even when the shape is fetched from the cache.
            foreach (var text in new[] { "oloo", "ogoo", "opoo", "oyoo", "oloo" })
            {
                var letters = RenderLetters(text);
                foreach (var i in new[] { 0, 2, 3 })
                {
                    Assert.InRange(Math.Abs(letters[i].Top - original[0].Top), 0, 1);
                    Assert.InRange(Math.Abs(letters[i].Bottom - original[0].Bottom), 0, 1);
                }
            }
        }
        finally { window.Close(); }
    }

    // These test strings have visible gaps between letters. Group consecutive ink
    // columns so that we can compare each painted 'o', regardless of highlight color.
    private static Rect[] LetterBounds(WriteableBitmap frame)
    {
        using var pixels = frame.Lock();
        var data = new byte[pixels.RowBytes * pixels.Size.Height];
        Marshal.Copy(pixels.Address, data, 0, data.Length);
        var letters = new List<Rect>();
        for (var x = 0; x < pixels.Size.Width; x++)
        {
            int top = pixels.Size.Height, bottom = -1;
            for (var y = 11; y < pixels.Size.Height - 11; y++)
            {
                if (data[y * pixels.RowBytes + x * 4 + 1] > 145) continue; // green in RGBA and BGRA
                top = Math.Min(top, y);
                bottom = y;
            }
            if (bottom < 0) continue;
            var strip = new Rect(x, top, 1, bottom - top + 1);
            if (letters.Count > 0 && letters[^1].Right == x) letters[^1] = letters[^1].Union(strip);
            else letters.Add(strip);
        }
        return [.. letters];
    }

    [AvaloniaTheory]
    [InlineData(ReaderFont.Inter, false, 580, 144, 100)]
    [InlineData(ReaderFont.Inter, true, 355, 112, 150)]
    [InlineData(ReaderFont.Lexend, false, 359, 112, 100)]
    [InlineData(ReaderFont.OpenDyslexic, true, 940, 288, 300)]
    [InlineData(ReaderFont.OpenDyslexic, false, 940, 288, 300)]
    [InlineData(ReaderFont.Inter, true, 940, 288, 300)]
    [InlineData(ReaderFont.Lexend, true, 940, 288, 300)]
    public void FocusInkStaysOnTheGuideAndWidthFittingKeepsTheBaseline(ReaderFont font, bool wide, int width, int height, int scale)
    {
        var word = new FocusWord { BaseFontSize = width < 500 ? 55 : 70, Typography = new(font, scale, true, wide, false) };
        var window = new Window { Width = width, Height = height, Content = word, Background = ReadingPalette.Day.Paper };
        window.Show();
        try
        {
            Rect Render(string text)
            {
                word.Show(text);
                using var frame = window.CaptureRenderedFrame()!;
                var ink = AccentBounds(frame, new Rect(word.Bounds.Size));
                Assert.True(Math.Abs(ink.Center.X - word.Bounds.Center.X) <= 1.5,
                    $"{font} ‘{text}’: highlighted ink at x={ink.Center.X}, expected {word.Bounds.Center.X}");
                return ink;
            }

            // Vary bearings, kerning, tracking, ligatures, grapheme length, fit-to-width and cache hits.
            string[] words = ["o", "ioi", "“WWoWWWW!”", "i", "W", "C", "D", "jar", "river", "offer", "office",
                "aéa", "ae\u0301a", "aq\u0301a", "jiffy", "fig", "ill", "__WWW", "extraordinarily", "New York", "Dr. Li", "3\u202f°C", "o"];
            foreach (var text in words) Render(text);

            // A flat-bottomed x sits on the baseline at both natural and fitted sizes.
            var single = Render("x");
            var fitted = Render(new string('x', 24));
            Assert.True(fitted.Height < single.Height);
            Assert.InRange(Math.Abs(single.Bottom - fitted.Bottom), 0, 1.5);

            word.Typography = word.Typography with { Scale = 80 };
            var smaller = Render("x");
            Assert.True(smaller.Height < single.Height);
            Assert.InRange(Math.Abs(smaller.Bottom - single.Bottom), 0, 1);
        }
        finally { window.Close(); }
    }

    // Measure the actual Skia pixels, excluding the guide ticks. A caret/advance box wouldn't detect
    // drift from asymmetric glyphs, kerning or the extra space to the right of a tracked glyph.
    internal static Rect AccentBounds(WriteableBitmap frame, Rect area, double density = 1)
    {
        using var pixels = frame.Lock();
        var red = pixels.Format == PixelFormat.Rgba8888 ? 0 : 2;
        var blue = 2 - red;
        var row = new byte[pixels.RowBytes];
        int left = pixels.Size.Width, top = pixels.Size.Height, right = -1, bottom = -1;
        for (var y = (int)((area.Top + 11) * density); y < (area.Bottom - 11) * density; y++)
        {
            Marshal.Copy(pixels.Address + pixels.RowBytes * y, row, 0, row.Length);
            for (var x = (int)(area.Left * density); x < area.Right * density; x++)
            {
                var offset = x * 4;
                if (row[offset + red] - Math.Max(row[offset + 1], row[offset + blue]) < 110) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = y;
            }
        }
        Assert.True(right >= left, "The highlighted character was not painted.");
        return new(left, top, right - left + 1, bottom - top + 1);
    }
}

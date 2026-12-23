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
    [InlineData(ReaderFont.Inter, false, 580, 144, 100)]
    [InlineData(ReaderFont.Inter, true, 355, 112, 150)]
    [InlineData(ReaderFont.Lexend, false, 359, 112, 100)]
    [InlineData(ReaderFont.OpenDyslexic, true, 940, 288, 300)]
    [InlineData(ReaderFont.OpenDyslexic, false, 940, 288, 300)]
    [InlineData(ReaderFont.Inter, true, 940, 288, 300)]
    [InlineData(ReaderFont.Lexend, true, 940, 288, 300)]
    public void FocusInkStaysBetweenTheGuidesAcrossWords(ReaderFont font, bool wide, int width, int height, int scale)
    {
        var word = new FocusWord { BaseFontSize = width < 500 ? 55 : 70, Typography = new(font, scale, true, wide, false) };
        var window = new Window { Width = width, Height = height, Content = word, Background = ReadingPalette.Day.Paper };
        window.Show();
        try
        {
            // Vary bearings, kerning, tracking, ligatures, grapheme length, fit-to-width and cache hits.
            string[] words = ["o", "ioi", "“WWoWWWW!”", "i", "W", "C", "D", "jar", "river", "offer", "office",
                "aéa", "ae\u0301a", "aq\u0301a", "jiffy", "fig", "ill", "__WWW", "extraordinarily", "o"];
            foreach (var text in words)
            {
                word.Show(text);
                using var frame = window.CaptureRenderedFrame()!;
                var ink = AccentBounds(frame, new Rect(word.Bounds.Size));
                var target = word.Bounds.Center;
                Assert.True(Math.Abs(ink.Center.X - target.X) <= 1.5 && Math.Abs(ink.Center.Y - target.Y) <= 1.5,
                    $"{font} ‘{text}’: highlighted ink centered at {ink.Center}, expected {target}");
            }
        }
        finally { window.Close(); }
    }

    // Measure the actual Skia pixels, excluding the guide ticks. A caret/advance box wouldn't detect
    // drift from asymmetric glyphs, kerning or the extra space to the right of a tracked glyph.
    internal static Rect AccentBounds(WriteableBitmap frame, Rect area)
    {
        using var pixels = frame.Lock();
        var red = pixels.Format == PixelFormat.Rgba8888 ? 0 : 2;
        var blue = 2 - red;
        var row = new byte[pixels.RowBytes];
        int left = pixels.Size.Width, top = pixels.Size.Height, right = -1, bottom = -1;
        for (var y = (int)area.Y + 12; y < area.Bottom - 12; y++)
        {
            Marshal.Copy(pixels.Address + pixels.RowBytes * y, row, 0, row.Length);
            for (var x = (int)area.X; x < area.Right; x++)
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

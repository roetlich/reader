using Avalonia.Media;
using Pace.Core;

namespace Pace.Views;

// Only typography and palette changes invalidate shaped words. Speed and input settings do not.
public readonly record struct ReadingStyle(ReaderFont Font, int Scale, bool Highlight, bool WideSpacing, bool Dark)
{
    private static readonly FontFamily Inter = new("fonts:Inter#Inter");
    private static readonly FontFamily Lexend = new("avares://Pace/Assets/Fonts#Lexend");
    private static readonly FontFamily OpenDyslexic = new("avares://Pace/Assets/Fonts#OpenDyslexic");

    public ReadingStyle(ReaderSettings settings) : this(settings.Font, settings.WordScale, settings.HighlightFocus,
        settings.WideSpacing, settings.DarkTheme)
    { }

    public FontFamily Family => Font switch
    {
        ReaderFont.Lexend => Lexend,
        ReaderFont.OpenDyslexic => OpenDyslexic,
        _ => Inter
    };

    public ReadingPalette Colors => Dark ? ReadingPalette.Night : ReadingPalette.Day;
    public double Tracking(double fontSize) => WideSpacing ? 0.07 * fontSize : 0;
}

public sealed class ReadingPalette
{
    public static readonly ReadingPalette Day = new(false);
    public static readonly ReadingPalette Night = new(true);
    private readonly IBrush _ink, _keyword, _number, _literal, _comment;
    public IBrush Accent { get; }
    public IBrush Paper { get; }
    public IBrush Selection { get; }
    public IPen Guide { get; }
    public IPen Mark { get; }
    public IReadOnlyList<IBrush> Dots { get; }

    private ReadingPalette(bool dark)
    {
        IBrush Pick(string day, string night) => Brush.Parse(dark ? night : day);
        _ink = Pick("#163739", "#FBFAF6");
        Paper = Pick("#FBFAF6", "#141D20");
        _keyword = Pick("#6642A0", "#DABBFF");
        _number = Pick("#854416", "#FFD482");
        _literal = Pick("#11675E", "#9BEAD6");
        _comment = Pick("#445E54", "#B6CFC7");
        Accent = Pick("#C84224", "#FFAA88");
        Selection = Pick("#CDE7DF", "#2B4D4D");
        Guide = new Pen(Pick("#D8E1DC", "#394849"), 1);
        Mark = new Pen(Accent, 2.25, lineCap: PenLineCap.Round);
        // Keep the warm focus accent distinct from the cooler peripheral cues.
        Dots = [Pick("#76B6AB", "#47786F"), Pick("#92A9D4", "#576C92"),
            Pick("#B39DCB", "#79628B"), Pick("#92B889", "#587B5D")];
    }

    public IBrush For(TokenKind kind) => kind switch
    {
        TokenKind.Keyword => _keyword,
        TokenKind.Number => _number,
        TokenKind.String => _literal,
        TokenKind.Comment => _comment,
        _ => _ink
    };
}

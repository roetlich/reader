using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Pace.Core;

namespace Pace.Views;

public sealed class MotionDots : Control
{
    private const int PerCorner = 3;
    private readonly record struct Dot(float Inset, float Along, float Radius, int Color);
    private Dot[]? _dots;
    private IMotionSource? _source;
    private readonly MotionFilter _filter = new();
    private (Vector2 Left, Vector2 Right) _points;
    private long _last;
    private bool _hasReading;
    private ReadingPalette _palette = ReadingPalette.Day;
    private double _wordTop, _wordBottom;

    internal void NewDocument() => _dots = null;

    // Randomize only the resting pattern. Shuffle one set of colors per row
    // so even a short screen gets a mix. Keep the pattern through pauses.
    private static Dot[] CreatePattern()
    {
        var random = Random.Shared;
        var dots = new Dot[4 * PerCorner];
        Span<int> colors = [0, 1, 2, 3];
        for (var row = 0; row < PerCorner; row++)
        {
            random.Shuffle(colors);
            for (var corner = 0; corner < colors.Length; corner++)
                dots[corner * PerCorner + row] = new(MotionFilter.MaxTravel + 6 + 16 * random.NextSingle(),
                    0.17f + 0.66f * random.NextSingle(), 3 + 1.5f * random.NextSingle(), colors[corner]);
        }
        return dots;
    }

    internal void SetWordBand(double top, double bottom)
    {
        _wordTop = top;
        _wordBottom = bottom;
        if (_hasReading) InvalidateVisual();
    }

    public void Listen(IMotionSource? source, ReadingPalette palette)
    {
        _palette = palette;
        if (source == _source) return;
        _source?.Stop();
        _source = source;
        _hasReading = false;
        _points = default;
        InvalidateVisual();
        if (_source is not { Available: true }) return;
        _dots ??= CreatePattern();
        _filter.Reset();
        _last = 0;
        _source.Start(Report);
    }

    private void Report(MotionSample sample)
    {
        if (_source is null) return;
        var now = Stopwatch.GetTimestamp();
        var elapsed = _last == 0 ? 0.02 : Stopwatch.GetElapsedTime(_last, now).TotalSeconds;
        _last = now;
        var next = _filter.Update(sample, elapsed);
        // Filter every reading, including 50 Hz Android samples. Avalonia merges
        // invalidations before the next frame; a stationary device needs no redraw.
        if (_hasReading && Vector2.DistanceSquared(_points.Left, next.Left) < 0.04f &&
            Vector2.DistanceSquared(_points.Right, next.Right) < 0.04f) return;
        _hasReading = true;
        _points = next;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (!_hasReading || _dots is null || Bounds.Width < 120) return;
        DrawBand(context, 0, _wordTop, _dots);
        DrawBand(context, _wordBottom, Bounds.Height, _dots.AsSpan(2 * PerCorner));
    }

    private void DrawBand(DrawingContext context, double top, double bottom, ReadOnlySpan<Dot> dots)
    {
        var height = bottom - top;
        if (height < 32) return;
        var count = Math.Clamp((int)(height / 62), 1, PerCorner);
        // Leave space for the entire sweep, including the largest dot. Short
        // landscape bands can still move sideways without crossing a guide.
        var travelY = Math.Min(MotionFilter.MaxTravel, height / 2 - 8);
        var margin = travelY + 6;
        var spacing = (height - 2 * margin) / count;
        for (var side = 0; side < 2; side++)
        {
            var delta = side == 0 ? _points.Left : _points.Right;
            for (var i = 0; i < count; i++)
            {
                var dot = dots[side * PerCorner + i];
                var x = (side == 0 ? dot.Inset : Bounds.Width - dot.Inset) + delta.X;
                var y = top + margin + (i + dot.Along) * spacing + delta.Y * travelY / MotionFilter.MaxTravel;
                context.DrawEllipse(_palette.Dots[dot.Color], null, new(x, y), dot.Radius, dot.Radius);
            }
        }
    }
}

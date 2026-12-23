using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Pace.Core;

namespace Pace.Views;

public sealed class MotionDots : Control
{
    private IMotionSource? _source;
    private MotionFilter _filter = new();
    private (Vector2 Left, Vector2 Right) _points;
    private long _last;
    private bool _hasReading;
    private IBrush _color = ReadingPalette.Day.Dot;

    public void Listen(IMotionSource? source, IBrush color)
    {
        if (source == _source) return;
        _source?.Stop();
        _source = source;
        _color = color;
        _hasReading = false;
        _points = default;
        InvalidateVisual();
        if (_source is not { Available: true }) return;
        _filter = new();
        _last = 0;
        _source.Start(Report);
    }

    private void Report(MotionSample sample)
    {
        if (_source is null) return;
        var now = Stopwatch.GetTimestamp();
        var elapsed = _last == 0 ? 0.02 : Stopwatch.GetElapsedTime(_last, now).TotalSeconds;
        if (_last != 0 && elapsed < 0.025) return;
        _last = now;
        var next = _filter.Update(sample, elapsed);
        // A stationary sensor should not cost a repaint. Keep motion independent from the glyph layer.
        if (_hasReading && Vector2.DistanceSquared(_points.Left, next.Left) < 0.04f &&
            Vector2.DistanceSquared(_points.Right, next.Right) < 0.04f) return;
        _hasReading = true;
        _points = next;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (!_hasReading || Bounds.Height < 150) return;
        var inset = Math.Clamp(Bounds.Width * 0.045, 12, 22);
        ReadOnlySpan<double> rows = [0.13, 0.26, 0.74, 0.87];
        foreach (var row in rows)
        {
            var y = Bounds.Height * row;
            context.DrawEllipse(_color, null, new(inset + _points.Left.X, y + _points.Left.Y), 3, 3);
            context.DrawEllipse(_color, null, new(Bounds.Width - inset + _points.Right.X, y + _points.Right.Y), 3, 3);
        }
    }
}

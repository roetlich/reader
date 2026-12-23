using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Threading;
using Pace.Core;

namespace Pace.Views;

public sealed class FocusWord : Control
{
    private readonly record struct ShapedWord(TextLayout Layout, Point Pivot, Rect Ink);
    // Keep ligatures such as 'fi' from absorbing the independently highlighted letter.
    private static readonly FontFeatureCollection Features = [new() { Tag = "liga", Value = 0 }, new() { Tag = "clig", Value = 0 }];

    // A bounded set of shaped words keeps common words and short rewinds inexpensive on mobile.
    private const int CacheLimit = 128;
    private readonly Dictionary<(string, TokenKind), ShapedWord> _cache = [];
    private readonly Queue<(string, TokenKind)> _order = [];
    private double _fontSize;
    private TokenKind _kind;
    private int _revision;
    private Action? _afterFrame;

    public string Word { get; private set; } = "";
    public Rect WordBounds { get; private set; }
    public double BaseFontSize
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    } = 55;

    public ReadingStyle Typography
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            ClearLayouts();
            InvalidateVisual();
        }
    } = new(new ReaderSettings());

    public void Show(string word, TokenKind kind = TokenKind.Text, Action? afterFrame = null)
    {
        Word = word;
        _kind = kind;
        _afterFrame = afterFrame;
        _revision++; // Even repeated words need distinct render acknowledgements.
        AutomationProperties.SetName(this, word);
        InvalidateVisual();
    }

    public void Clear()
    {
        Show("");
        WordBounds = default;
        ClearLayouts();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ClearLayouts();
        base.OnDetachedFromVisualTree(e);
    }

    private void ClearLayouts()
    {
        foreach (var entry in _cache.Values) entry.Layout.Dispose();
        _cache.Clear();
        _order.Clear();
    }

    private ShapedWord Shape()
    {
        var size = BaseFontSize * Typography.Scale / 100;
        if (size != _fontSize)
        {
            ClearLayouts();
            _fontSize = size;
        }
        var key = (Word, _kind);
        if (_cache.TryGetValue(key, out var shaped)) return shaped;
        var (start, length) = Pacing.Focus(Word).GetOffsetAndLength(Word.Length);
        var face = new Typeface(Typography.Family,
            weight: Typography.Font == ReaderFont.Inter ? FontWeight.Medium : FontWeight.Normal);
        var colors = Typography.Colors;
        var layout = new TextLayout(Word, face, size, colors.For(_kind), letterSpacing: Typography.Tracking(size),
            fontFeatures: Features, textStyleOverrides: Typography.Highlight
                ? [new(start, length, new GenericTextRunProperties(face, size, foregroundBrush: colors.Accent, fontFeatures: Features))]
                : null);
        shaped = MeasureInk(layout, start, colors.Accent);
        if (_order.Count == CacheLimit && _cache.Remove(_order.Dequeue(), out var evicted))
            evicted.Layout.Dispose();
        _order.Enqueue(key);
        _cache.Add(key, shaped);
        return shaped;
    }

    private static ShapedWord MeasureInk(TextLayout layout, int start, IBrush accent)
    {
        // Hit-testing includes tracking and side bearings. Use the ink in visual order instead,
        // aligning each run to the same baseline as TextLayout.Draw.
        var line = layout.TextLines[0];
        var x = line.Start;
        Rect ink = default, focus = default;
        foreach (var run in line.TextRuns)
        {
            if (run is not ShapedTextRun shaped) continue;
            var offset = new Vector(x, line.Baseline - shaped.Baseline);
            var glyphs = shaped.GlyphRun;
            var bounds = glyphs.InkBounds;
            if (shaped.Properties.ForegroundBrush == accent)
            {
                var outline = FocusOutline(glyphs);
                if (outline.Width > 0) bounds = outline;
                focus = focus.Union(bounds.Translate(offset));
            }
            ink = ink.Union(bounds.Translate(offset));
            x += shaped.Size.Width;
        }
        var pivot = focus.Width > 0 ? focus.Center : layout.HitTestTextPosition(start).Center;
        return new(layout, pivot, ink);
    }

    // At high zoom the conservative bounds can include empty space around curve control points.
    // Measure the focal outline once per cache entry. Skia's BuildGeometry uses advances but omits
    // per-glyph offsets, so position combining marks explicitly for multi-glyph graphemes.
    private static Rect FocusOutline(GlyphRun glyphs)
    {
        var infos = glyphs.GlyphInfos;
        if (infos.Count == 1) return glyphs.BuildGeometry().Bounds.Translate(infos[0].GlyphOffset);

        Rect ink = default;
        var x = 0d;
        foreach (var info in infos)
        {
            using var single = new GlyphRun(glyphs.GlyphTypeface, glyphs.FontRenderingEmSize,
                glyphs.Characters, glyphIndices: [info.GlyphIndex], baselineOrigin: glyphs.BaselineOrigin);
            var bounds = single.BuildGeometry().Bounds.Translate(new Vector(x, 0) + info.GlyphOffset);
            ink = ink.Union(bounds);
            x += info.GlyphAdvance;
        }
        return ink;
    }

    public override void Render(DrawingContext context)
    {
        if (Word.Length == 0 || Bounds.Width < 8 || Bounds.Height < 24) return;
        var area = new Rect(Bounds.Size);
        var center = area.Center;
        var colors = Typography.Colors;
        context.DrawRectangle(Brushes.Transparent, null, area);
        context.DrawLine(colors.Guide, new(0, 1), new(area.Width, 1));
        context.DrawLine(colors.Guide, new(0, area.Height - 1), new(area.Width, area.Height - 1));
        context.DrawLine(colors.Mark, new(center.X, 1), new(center.X, 9));
        context.DrawLine(colors.Mark, new(center.X, area.Height - 1), new(center.X, area.Height - 9));

        // Pin the actual shaped glyph, including variable-width faces and combining marks.
        var (layout, pivot, ink) = Shape();
        var radiusX = Math.Max(pivot.X - ink.Left, ink.Right - pivot.X);
        var radiusY = Math.Max(pivot.Y - ink.Top, ink.Bottom - pivot.Y);
        var scale = Math.Min(1, Math.Min((center.X - 3) / Math.Max(1, radiusX), (center.Y - 11) / Math.Max(1, radiusY)));
        var hitCenter = center + (ink.Center - pivot) * scale;
        var hitWidth = Math.Max(44, ink.Width * scale);
        var hitHeight = Math.Max(44, ink.Height * scale);
        WordBounds = new(hitCenter.X - hitWidth / 2, hitCenter.Y - hitHeight / 2, hitWidth, hitHeight);
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            layout.Draw(context, new(center.X / scale - pivot.X, center.Y / scale - pivot.Y));

        // Render() only records instructions. A marker *after* the glyphs runs when those instructions
        // are replayed, even if a slow compositor combined several invalidations or skipped a frame.
        if (_afterFrame is not null && ElementComposition.GetElementVisual(this) is { } visual)
            context.Custom(new FrameMarker(this, area, _revision, visual.Compositor.RequestCompositionBatchCommitAsync().Rendered));
    }

    private sealed class FrameMarker(FocusWord owner, Rect bounds, int revision, Task rendered) : ICustomDrawOperation
    {
        private int _acknowledged;
        public Rect Bounds => bounds;
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (Interlocked.Exchange(ref _acknowledged, 1) == 0) Notify();
        }

        private async void Notify()
        {
            // A retained draw list can run on the render thread. Wait for the pass to end, then
            // return to the UI thread. A pause, seek or replacement invalidates pending callbacks.
            var delayedReplay = rendered.IsCompleted;
            await Dispatcher.UIThread.AwaitWithPriority(rendered, DispatcherPriority.Background);
            if (delayedReplay && revision == owner._revision && ElementComposition.GetElementVisual(owner) is { } visual)
            {
                // A surface can be unavailable when the original batch completes. Fence the later replay.
                var next = visual.Compositor.RequestCompositionBatchCommitAsync();
                await Dispatcher.UIThread.AwaitWithPriority(next.Rendered, DispatcherPriority.Background);
            }
            if (revision != owner._revision || !owner.IsEffectivelyVisible) return;
            var callback = owner._afterFrame;
            owner._afterFrame = null;
            callback?.Invoke();
        }
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Threading;
using Pace.Core;

namespace Pace.Views;

public sealed class FocusWord : Control
{
    private readonly record struct ShapedWord(TextLayout Layout, Point Anchor, Rect Ink);
    private const double GuideInset = 11;
    private const double MinGuideHeight = 2 * GuideInset + 2;
    private const double AscentFraction = 0.75;

    // Keep ligatures such as 'fi' from absorbing the independently highlighted letter.
    private static readonly FontFeatureCollection Features = [new() { Tag = "liga", Value = 0 }, new() { Tag = "clig", Value = 0 }];

    // A bounded set of shaped words keeps common words and short rewinds inexpensive on mobile.
    private const int CacheLimit = 128;
    private readonly Dictionary<(string, TokenKind), ShapedWord> _cache = [];
    private readonly Queue<(string, TokenKind)> _order = [];
    private double _fontSize;
    private double? _parentBaseline;
    private Rect _lineBox; // Reference ink range relative to the font baseline.
    private TokenKind _kind;
    private (TextLayout Layout, double Left, double Scale)? _painted;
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

    private Typeface Face => new(Typography.Family,
        weight: Typography.Font == ReaderFont.Inter ? FontWeight.Medium : FontWeight.Normal);
    private double FontSize => BaseFontSize * Typography.Scale / 100;
    private static double Baseline(double height) => GuideInset + (height - 2 * GuideInset) * AscentFraction;

    // Set the guide height and return its top in parent coordinates. The font's
    // ascent at maximum zoom determines headroom for the entire zoom range.
    internal double FitGuides(double top, double bottom, double maxZoom, double preferredBaseline)
    {
        bottom = Math.Max(top + MinGuideHeight, bottom);
        var metrics = Face.GlyphTypeface.Metrics;
        var ascent = -metrics.Ascent * (BaseFontSize * maxZoom / 100) / metrics.DesignEmHeight;
        // Leave two pixels for outline overshoot and layout rounding.
        var baseline = Math.Max(preferredBaseline, top + GuideInset + Math.Ceiling(ascent) + 2);
        baseline = Math.Min(baseline, top + Baseline(bottom - top));

        // Snap once in parent coordinates. A half-pixel baseline can be rasterized
        // differently for an unscaled glyph and one drawn with a fit transform.
        var density = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        baseline = LayoutHelper.RoundLayoutValue(baseline, density);

        // The guides can grow independently above and below the baseline. Never
        // use this word's ink to size them or to move the surrounding controls.
        var lineHeight = 1.8 * FontSize;
        var start = Math.Max(top, baseline - GuideInset - lineHeight * AscentFraction);
        var end = Math.Min(bottom, baseline + GuideInset + lineHeight * (1 - AscentFraction));
        Height = end - start;
        _parentBaseline = baseline;
        InvalidateVisual();
        return start;
    }

    public void Show(string word, TokenKind kind = TokenKind.Text, Action? afterFrame = null)
    {
        _painted = null;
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
        _painted = null;
        foreach (var entry in _cache.Values) entry.Layout.Dispose();
        _cache.Clear();
        _order.Clear();
    }

    internal int? HitCharacter(Point point)
    {
        if (_painted is not { } painted || !WordBounds.Contains(point)) return null;
        // Undo the actual fit and focus translation. Keep the full tap height
        // even for small type; only the horizontal position selects the word.
        var x = point.X / painted.Scale - painted.Left;
        return painted.Layout.HitTestPoint(new(x, painted.Layout.Height / 2)).CharacterHit.FirstCharacterIndex;
    }

    private ShapedWord Shape()
    {
        var size = FontSize;
        if (size != _fontSize)
        {
            ClearLayouts();
            _fontSize = size;
        }
        var key = (Word, _kind);
        if (_cache.TryGetValue(key, out var shaped)) return shaped;
        var (start, length) = Pacing.Focus(Word).GetOffsetAndLength(Word.Length);
        var face = Face;
        var colors = Typography.Colors;
        var tracking = Typography.Tracking(size);
        if (_cache.Count == 0) _lineBox = MeasureLineBox(face, size, tracking);
        var layout = new TextLayout(Word, face, size, colors.For(_kind), letterSpacing: tracking,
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

    private static Rect MeasureLineBox(Typeface face, double size, double tracking)
    {
        // Reserve the same size for short words even in a tight viewport. A capital,
        // dotted i, ascender and descender define the normal vertical range.
        using var sample = new TextLayout("Hinge", face, size, Brushes.Black, letterSpacing: tracking, fontFeatures: Features);
        var line = sample.TextLines[0];
        var bottom = line.Height + line.OverhangAfter - line.Baseline;
        return new(0, bottom - line.Extent, line.Width, line.Extent);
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
        var focusX = focus.Width > 0 ? focus.Center.X : layout.HitTestTextPosition(start).Center.X;
        return new(layout, new(focusX, line.Baseline), ink);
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
        if (Word.Length == 0 || Bounds.Width < 8 || Bounds.Height < MinGuideHeight) return;
        var area = new Rect(Bounds.Size);
        var center = area.Center;
        var colors = Typography.Colors;
        context.DrawRectangle(Brushes.Transparent, null, area);
        context.DrawLine(colors.Guide, new(0, 1), new(area.Width, 1));
        context.DrawLine(colors.Guide, new(0, area.Height - 1), new(area.Width, area.Height - 1));
        context.DrawLine(colors.Mark, new(center.X, 1), new(center.X, 9));
        context.DrawLine(colors.Mark, new(center.X, area.Height - 1), new(center.X, area.Height - 9));

        var (layout, anchor, ink) = Shape();
        // Subtract the actual (pixel-rounded) guide position so scaling a long word
        // or tall accent leaves the baseline on the same screen pixel at any DPI.
        var baseline = _parentBaseline - Bounds.Top ?? Baseline(area.Height);
        var target = new Point(center.X, Math.Clamp(baseline, GuideInset + 1, area.Height - GuideInset - 1));
        var radiusX = Math.Max(_lineBox.Width / 2, Math.Max(anchor.X - ink.Left, ink.Right - anchor.X));
        var ascent = Math.Max(-_lineBox.Top, anchor.Y - ink.Top);
        var descent = Math.Max(_lineBox.Bottom, ink.Bottom - anchor.Y);
        var scale = Math.Min(1, (center.X - 3) / radiusX);
        scale = Math.Min(scale, (target.Y - GuideInset) / ascent);
        scale = Math.Min(scale, (area.Height - GuideInset - target.Y) / descent);
        var hitCenter = target + (ink.Center - anchor) * scale;
        var hitWidth = Math.Max(44, ink.Width * scale);
        var hitHeight = Math.Max(44, ink.Height * scale);
        WordBounds = new(hitCenter.X - hitWidth / 2, hitCenter.Y - hitHeight / 2, hitWidth, hitHeight);
        var origin = new Point(target.X / scale - anchor.X, target.Y / scale - anchor.Y);
        _painted = (layout, origin.X, scale);
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            layout.Draw(context, origin);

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

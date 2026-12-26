using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Pace.Core;

namespace Pace.Views;

public sealed partial class PassageView : ScrollViewer
{
    private readonly Surface _surface = new();
    private int _fling;
    private (int Id, Vector Offset) _interrupted;

    public PassageView()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Content = _surface;

        // A flick can outlive a pause, jump or document change. The presenter applies its
        // delta before this event bubbles up; restore the requested offset and end that fling.
        ScrollGestureInertiaStarting += (_, e) => _fling = e.Id;
        AddHandler(ScrollGestureEvent, (_, e) =>
        {
            if (e.Id != _interrupted.Id) return;
            e.ShouldEndScrollGesture = true;
            SetCurrentValue(OffsetProperty, _interrupted.Offset);
        }, handledEventsToo: true);
    }

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public void Load(ReadingDocument? document)
    {
        _surface.Load(document);
        _interrupted = (_fling, _surface.Offset);
    }

    public void ApplySettings(ReaderSettings settings) => _surface.ApplyStyle(new(settings.Font,
        settings.SentenceScale, false, settings.WideSpacing, settings.DarkTheme));

    public void ShowPosition(int index)
    {
        _surface.ShowPosition(index);
        _interrupted = (_fling, _surface.Offset);
    }

    public int? HitWord(Point point) => this.TranslatePoint(point, _surface) is { } local
        ? _surface.HitWord(local) : null;

    public Rect? WordBounds(int index) => _surface.TranslatePoint(default, this) is { } origin
        ? _surface.WordBounds(index)?.Translate((Vector)origin) : null;

    // Let the native viewer handle wheel, touch, inertia and the scrollbar, but keep the drawing
    // surface viewport-sized even when the last line is millions of pixels from the first.
    private sealed class Surface : Control, ILogicalScrollable
    {
        private readonly Dictionary<int, Page> _nearby = [];
        private ReadingDocument? _document;
        private ReadingStyle _style = new(ReaderFont.Inter, 100, false, false, false);
        private int _current;
        private Block[] _blocks = [];
        private int[] _starts = [];
        private bool[] _measured = [];
        private double[] _tops = [];
        private double _fontSize, _lineHeight, _left, _padding, _offset;
        private bool _publishing;

        public bool IsLogicalScrollEnabled => true;
        public bool CanHorizontallyScroll { get; set; }
        public bool CanVerticallyScroll { get; set; }
        public Size Viewport { get; private set; }
        public Size Extent => new(Viewport.Width, _tops.Length == 0 ? 0 : _tops[^1] + _padding);
        public Size ScrollSize => new(0, 2 * _lineHeight);
        public Size PageScrollSize => Viewport;
        public Vector Offset
        {
            get => new(0, _offset);
            set
            {
                if (!_publishing && value.Y != _offset && _tops.Length > 0) ScrollTo(value.Y);
            }
        }

        public event EventHandler? ScrollInvalidated;
        public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);
        public bool BringIntoView(Control target, Rect targetRect) => false;
        public Control? GetControlInDirection(NavigationDirection direction, Control? from) => null;

        public void Load(ReadingDocument? document)
        {
            _document = document;
            _current = 0;
            _mouseY = null;
            _dragging = false;
            _blocks = document is null ? [] : Page.Index(document);
            Reflow(Viewport, _style, reset: true);
        }

        public void ApplyStyle(ReadingStyle style)
        {
            if (style != _style) Reflow(Viewport, style);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (finalSize != Viewport) Reflow(finalSize, _style);
            return finalSize;
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            Reflow(default, _style, reset: true);
            InvalidateArrange();
            base.OnDetachedFromVisualTree(e);
        }

        private void Reflow(Size size, ReadingStyle style, bool reset = false)
        {
            // Anchor a resize to the selection, or to the line the reader has scrolled to.
            var anchor = _current;
            var fraction = 0.5;
            if (!reset && _nearby.Count > 0)
            {
                var word = WordBounds(_current);
                if (word is null)
                {
                    anchor = HitWord(new Rect(Viewport).Center, nearest: true) ?? anchor;
                    word = WordBounds(anchor);
                }
                if (word is { } bounds) fraction = bounds.Center.Y / Viewport.Height;
            }

            foreach (var cached in _nearby.Values) cached.Layout.Dispose();
            _nearby.Clear();
            Viewport = size;
            _style = style;
            if (_document is null || size.Width < 32 || size.Height <= 0)
            {
                _starts = [];
                _measured = [];
                _tops = [];
                Publish(0);
                return;
            }

            _fontSize = (size.Width < 600 ? 18 : 20) * style.Scale / 100d;
            _lineHeight = Math.Ceiling(_fontSize * (style.WideSpacing ? 1.8 : 1.55));
            _padding = Math.Min(size.Height / 8, size.Width < 600 ? 16 : 24);
            _left = Math.Max(Math.Min(20, size.Width / 8), (size.Width - Math.Min(720, _fontSize * 35)) / 2);

            // Only the scrollbar needs an estimate for unseen text. A seek resolves its target by
            // token index and uses actual shaped line coordinates, independent of these estimates.
            var advance = 0.54 * _fontSize + style.Tracking(_fontSize);
            _starts = new int[_blocks.Length + 1];
            _starts[^1] = _document.Tokens.Count;
            _measured = new bool[_starts.Length];
            _tops = new double[_starts.Length];
            _tops[0] = _padding;
            for (var i = 0; i < _blocks.Length; i++)
            {
                var (first, length, hardLines) = _blocks[i];
                _starts[i] = first;
                var lines = Math.Max(hardLines, Math.Ceiling(length * advance / ColumnWidth));
                _tops[i + 1] = _tops[i] + lines * _lineHeight;
            }
            var (number, local, wordHeight) = Locate(anchor);
            var half = Math.Min(wordHeight, size.Height) / 2;
            var target = Math.Clamp(fraction * size.Height, half, size.Height - half);
            Center(number, local + size.Height / 2 - target);
        }

        private double ColumnWidth => Viewport.Width - 2 * _left;
        private double MaxOffset => Math.Max(0, Extent.Height - Viewport.Height);

        private int PageAt(int index)
        {
            var i = Array.BinarySearch(_starts, index);
            return i < 0 ? ~i - 1 : i;
        }

        private int PageAt(double y)
        {
            var i = Array.BinarySearch(_tops, y);
            return Math.Clamp(i < 0 ? ~i - 1 : i, 0, _tops.Length - 2);
        }

        private Page MeasurePage(int number)
        {
            if (_nearby.TryGetValue(number, out var page)) return page;
            // Freeze a boundary once either side has been laid out: scrolling back must not
            // rewrap anything already visible, even after its neighbor has left the cache.
            var canWrap = !_measured[number] && !_measured[number + 1];
            page = new(_document!, _starts[number], _starts[number + 1], _style, _fontSize, _lineHeight, ColumnWidth, canWrap);
            _starts[number + 1] = page.End;
            _measured[number] = true;
            _nearby.Add(number, page);
            var correction = _tops[number] + page.Height - _tops[number + 1];
            if (correction != 0)
                for (var i = number + 1; i < _tops.Length; i++) _tops[i] += correction;
            return page;
        }

        private (int Page, double Y, double Height) Locate(int index)
        {
            var number = PageAt(index);
            // A jump into a long paragraph needs at most one preceding block to establish the
            // incoming soft wrap. Never walk back to the start of the paragraph.
            if (number > 0 && !_measured[number] && !_measured[number - 1] && Page.ContinuesParagraph(_document!, _starts[number]))
                MeasurePage(number - 1);
            var page = MeasurePage(number);
            while (index >= page.End) page = MeasurePage(++number);
            var (center, height) = page.WordPosition(index);
            return (number, center, height);
        }

        private void ScrollTo(double offset)
        {
            if (offset <= 0) Center(0, 0);
            else if (offset >= MaxOffset)
            {
                var last = _tops.Length - 2;
                Center(last, MeasurePage(last).Height);
            }
            else
            {
                var y = offset + Viewport.Height / 2;
                var page = PageAt(y);
                var local = y - _tops[page];
                var estimate = _tops[page + 1] - _tops[page];
                Center(page, local * MeasurePage(page).Height / estimate);
            }
        }

        // Keep a viewport on either side of the center. When we measure earlier pages, the
        // absolute offset changes with their heights, but the line under the finger stays put.
        private void Center(int page, double localY)
        {
            int first = page, last = page;
            var height = MeasurePage(page).Height;
            var before = Math.Min(localY, height);
            var after = height - Math.Max(0, localY);
            while (first > 0 && before < Viewport.Height) before += MeasurePage(--first).Height;
            while (last < _tops.Length - 2 && after < Viewport.Height) after += MeasurePage(++last).Height;
            foreach (var (number, cached) in _nearby)
            {
                if (number >= first - 1 && number <= last + 1) continue;
                cached.Layout.Dispose();
                _nearby.Remove(number);
            }
            Publish(Math.Clamp(_tops[page] + localY - Viewport.Height / 2, 0, MaxOffset));
        }

        private void Publish(double offset)
        {
            _offset = offset;
            _publishing = true;
            try { RaiseScrollInvalidated(EventArgs.Empty); }
            finally { _publishing = false; }
            InvalidateVisual();
        }

        public void ShowPosition(int index)
        {
            if (_document is null || (uint)index >= _document.Tokens.Count) return;
            _current = index;
            if (_tops.Length == 0) return;
            var nearby = _nearby.ContainsKey(PageAt(index));
            var (number, local, wordHeight) = Locate(index);
            var y = _tops[number] + local - _offset;
            var height = Viewport.Height;
            var comfort = Math.Min(height / 4, 2 * _lineHeight);
            var inset = Math.Min(height / 2, Math.Max(comfort, wordHeight / 2));
            if (nearby && y >= inset && y <= height - inset) InvalidateVisual();
            else
            {
                var target = nearby && y >= 0 && y <= height ? Math.Clamp(y, inset, height - inset) : height / 2;
                Center(number, local + height / 2 - target);
            }
        }

        private Vector Origin(int number) => new(_left, _tops[number] + _nearby[number].Gap - _offset);

        public int? HitWord(Point point, bool nearest = false)
        {
            if (_tops.Length == 0 || !new Rect(Viewport).Contains(point)) return null;
            var number = PageAt(point.Y + _offset);
            return _nearby.TryGetValue(number, out var page) ? page.HitWord(point - Origin(number), nearest) : null;
        }

        public Rect? WordBounds(int index)
        {
            if (_tops.Length == 0 || _document is null || (uint)index >= _document.Tokens.Count) return null;
            var number = PageAt(index);
            if (!_nearby.TryGetValue(number, out var page)) return null;
            var viewport = new Rect(Viewport);
            Rect best = default;
            // A wrapped or bidirectional token can have several disjoint pieces. Return a
            // visible piece whose center can be tapped, not a union covering unrelated words.
            foreach (var part in page.Bounds(index))
            {
                var visible = part.Translate(Origin(number)).Intersect(viewport);
                if (visible.Width * visible.Height > best.Width * best.Height) best = visible;
            }
            return best.Width > 0 ? best : null;
        }

        public override void Render(DrawingContext context)
        {
            var colors = _style.Colors;
            context.FillRectangle(colors.Paper, new Rect(Bounds.Size));
            foreach (var (number, page) in _nearby)
            {
                var origin = Origin(number);
                if (origin.Y >= Viewport.Height || origin.Y + page.Layout.Height <= 0) continue;
                if (_current >= _starts[number] && _current < _starts[number + 1])
                {
                    foreach (var part in page.Bounds(_current))
                    {
                        var highlight = part.Translate(origin).Inflate(new Thickness(1.5, -1));
                        context.DrawRectangle(colors.Selection, null, highlight, 5, 5);
                    }
                }
                var y = origin.Y;
                for (var i = 0; i < page.Lines; i++)
                {
                    if (y >= Viewport.Height) break;
                    var line = page.Layout.TextLines[i];
                    if (y + line.Height > 0) line.Draw(context, new(_left, y));
                    y += line.Height;
                }
            }
        }

        // The native scroll gesture covers touch and pen. A mouse can also pan the paper;
        // leave presses alone until there's actual movement so taps and holds still route.
        private double? _mouseY;
        private bool _dragging;

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (e.Pointer.Type == PointerType.Mouse && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                _mouseY = e.GetPosition(this).Y;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (e.Pointer.Type != PointerType.Mouse || _mouseY is not { } last || MaxOffset <= 0 ||
                !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            var y = e.GetPosition(this).Y;
            if (!_dragging && Math.Abs(last - y) <= 8) return;
            _dragging = true;
            _mouseY = y;
            e.PreventGestureRecognition();
            ScrollTo(_offset + last - y);
            e.Handled = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (e.Pointer.Type != PointerType.Mouse) return;
            e.Handled |= _dragging;
            _mouseY = null;
            _dragging = false;
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            if (e.Pointer.Type != PointerType.Mouse) return;
            _mouseY = null;
            _dragging = false;
        }
    }
}

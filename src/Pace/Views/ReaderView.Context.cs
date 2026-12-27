using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Pace.Core;

namespace Pace.Views;

public partial class ReaderView
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };
    public DictionaryLookup Dictionary { get; set; } = new(Http);
    private CancellationTokenSource? _pending;
    private int? _requested;
    private bool _hovering;
    private Segment _excerpt;
    private int _contextOffset;
    private int _contextIndex = -1;
    private readonly Run _before = new(), _current = new() { FontWeight = FontWeight.SemiBold }, _after = new();

    private void ClearSentence()
    {
        _contextIndex = -1;
        ContextText.Inlines!.Clear();
        _before.Text = _current.Text = _after.Text = null;
    }

    private void ShowSentence(bool reflow = false)
    {
        if (_session is null || !reflow && _contextIndex == _session.Index) return;
        _contextIndex = _session.Index;
        var document = _session.Document;
        var words = document.Tokens;
        var sentence = _session.Sentence;
        var scale = _settings.SentenceScale / 100d * (_settings.WideSpacing ? 1.3 : 1);
        var budget = (int)((Bounds.Height < 445 ? 76 : Bounds.Width < 600 ? 108 : 180) / scale);
        _excerpt = document.Excerpt(_session.Index, budget);
        var inlines = ContextText.Inlines!;
        var prefix = _excerpt.Start > sentence.Start ? "… " : "";
        var suffix = _excerpt.End < sentence.End ? " …" : "";
        var first = words[_excerpt.Start].Offset;
        if (_excerpt.Start == sentence.Start && _session.Current.Kind != TokenKind.Text)
        {
            // Keep source indentation visible, while bounding whitespace on generated files.
            var indent = document.Source.AsSpan(Math.Max(0, first - 12)..first);
            prefix = indent[(indent.LastIndexOf('\n') + 1)..].ToString();
        }
        _contextOffset = first - prefix.Length;
        if (_session.Current.Kind == TokenKind.Text && !_settings.WideSpacing)
        {
            // Only the selection has a different style. Keep these runs attached
            // between sentences, preserving source offsets for hit testing.
            if (inlines.Count == 0 || inlines[0] != _before)
            {
                inlines.Clear();
                inlines.AddRange([_before, _current, _after]);
            }
            var current = _session.Current;
            var last = words[_excerpt.End - 1].End;
            _before.Text = string.Concat(prefix, document.Source.AsSpan(first..current.Offset)).Replace('\n', ' ');
            _current.Text = CurrentWord.Word;
            _current.Background = CurrentWord.Typography.Colors.Selection;
            _after.Text = string.Concat(document.Source.AsSpan(current.End..last), suffix).Replace('\n', ' ');
        }
        else
        {
            inlines.Clear();
            ShowStyledExcerpt(document, prefix, suffix);
        }
        ContextArea.Offset = default;
        // Bring the selected word into view only after the paused text has reflowed.
        Dispatcher.UIThread.Post(ScrollToCurrent, DispatcherPriority.Loaded);
    }

    private void ShowStyledExcerpt(ReadingDocument document, string prefix, string suffix)
    {
        var words = document.Tokens;
        var inlines = ContextText.Inlines!;
        if (prefix.Length > 0) inlines.Add(new Run(prefix));
        var colors = CurrentWord.Typography.Colors;
        for (var i = _excerpt.Start; i < _excerpt.End; i++)
        {
            var token = words[i];
            if (i > _excerpt.Start && words[i - 1].End < token.Offset)
            {
                var gap = new Run(document.Source[words[i - 1].End..token.Offset].Replace('\n', ' '));
                // Larger type for spaces also raises the line's baseline and can clip
                // the paused text when a zoomed word leaves just one line of context.
                if (_settings.WideSpacing && token.Kind == TokenKind.Text)
                    gap.LetterSpacing = ContextText.LetterSpacing + 0.27 * ContextText.FontSize;
                inlines.Add(gap);
            }
            var run = new Run(document.AsSpan(token).ToString()) { Foreground = colors.For(token.Kind) };
            if (i == _contextIndex)
            {
                run.Background = colors.Selection;
                run.FontWeight = FontWeight.SemiBold;
            }
            inlines.Add(run);
        }
        if (suffix.Length > 0) inlines.Add(new Run(suffix));
    }

    private void ScrollToCurrent()
    {
        if (_session is not { Playing: false } || ContextArea.Extent.Height <= ContextArea.Viewport.Height) return;
        var line = ContextText.TextLayout.HitTestTextPosition(_session.Current.Offset - _contextOffset);
        ContextArea.Offset = new(0, Math.Max(0, line.Center.Y - ContextArea.Viewport.Height / 2));
    }

    private int? HitWord(object? target, Point point)
    {
        if (_session is null) return null;
        if (target == Passage) return Passage.HitWord(point);
        int offset;
        Segment range;
        if (target == CurrentWord)
        {
            if (_session.Frame.Count == 1) return CurrentWord.WordBounds.Contains(point) ? _session.Index : null;
            if (CurrentWord.HitCharacter(point) is not { } character) return null;
            offset = _session.Current.Offset + character;
            range = _session.Frame;
        }
        else
        {
            var hit = ContextText.TextLayout.HitTestPoint(point);
            if (!hit.IsInside) return null;
            offset = hit.CharacterHit.FirstCharacterIndex + _contextOffset;
            range = _excerpt;
        }
        for (var i = range.Start; i < range.End; i++)
        {
            var word = _session.Document.Tokens[i];
            if (word.Offset <= offset && offset < word.End) return i;
        }
        return null;
    }

    private void WordTapped(object? sender, TappedEventArgs e)
    {
        if (_session is null || !_settings.Definitions && _session.Frame.Count == 1) return;
        if (HitWord(sender, e.GetPosition((Visual?)sender)) is not { } index) return;
        if (_session.Playing) PauseAt(index);
        if (_settings.Definitions) Request(index, false);
    }

    private void WordHovered(object? sender, PointerEventArgs e)
    {
        if (!_settings.Definitions || e.Pointer.Type != PointerType.Mouse || _session is not { Playing: false } ||
            _candidate is not null || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var index = HitWord(sender, e.GetPosition((Visual?)sender));
        if (index == _requested) return;
        if (index.HasValue) Request(index.Value, true);
        else WordExited(sender, e);
    }

    private void WordExited(object? sender, PointerEventArgs e)
    {
        if (_hovering && e.Pointer.Type == PointerType.Mouse && (_pending is not null || !DefinitionCard.IsVisible))
            DismissDefinition();
    }

    private async void Request(int index, bool hover)
    {
        if (_session is null) return;
        DismissDefinition();
        _requested = index;
        _hovering = hover;
        var document = _session.Document;
        var token = document.Tokens[index];
        var sentence = document.SegmentAt(index);
        if (_showingPage)
        {
            Grid.SetRowSpan(DefinitionCard, 3);
            DefinitionCard.VerticalAlignment = Passage.WordBounds(index)?.Center.Y < Passage.Bounds.Height / 2
                ? Avalonia.Layout.VerticalAlignment.Bottom : Avalonia.Layout.VerticalAlignment.Top;
        }
        using var request = _pending = new CancellationTokenSource();
        try
        {
            if (hover) await Task.Delay(400, request.Token);
            var word = document.AsSpan(token).ToString();
            var lookup = Dictionary.FindAsync(word, document.MemoryOf(sentence), request.Token);
            if (!lookup.IsCompleted)
            {
                DefinitionTitle.Text = $"Looking up “{word}”…";
                SetDefinitionLoading(true);
                DefinitionCard.IsVisible = true;
            }
            var result = await lookup;
            if (_pending != request || result is null) return;
            SetDefinitionLoading(false);
            DefinitionTitle.Text = $"{result.Word}  ·  {result.PartOfSpeech}  ·  {result.Language.ToUpperInvariant()}";
            DefinitionBody.Text = result.Meaning;
            DefinitionScroll.ScrollToHome();
            SourceLink.NavigateUri = result.Source;
            DefinitionCard.IsVisible = true;
        }
        catch (OperationCanceledException) { }
        finally
        {
            // Only the active request owns the card. A slow cancellation must not clear a later lookup.
            if (_pending == request)
            {
                _pending = null;
                if (DefinitionLoading.IsVisible) HideDefinition();
            }
        }
    }

    private void SetDefinitionLoading(bool loading)
    {
        DefinitionScroll.IsVisible = !loading;
        DefinitionLoading.IsVisible = DefinitionLoading.IsIndeterminate = loading;
    }

    private void HideDefinition()
    {
        DefinitionCard.IsVisible = false;
        SetDefinitionLoading(false);
    }

    private void CloseDefinition(object? sender, RoutedEventArgs e) => DismissDefinition();

    public bool DismissDefinition()
    {
        var pending = _pending;
        _pending = null;
        pending?.Cancel();
        _requested = null;
        var visible = DefinitionCard.IsVisible;
        if (visible) HideDefinition();
        return visible;
    }
}

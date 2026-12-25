using Avalonia;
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

    private void ShowSentence()
    {
        if (_session is null) return;
        var document = _session.Document;
        var words = document.Tokens;
        var sentence = _session.Sentence;
        var scale = _settings.SentenceScale / 100d * (_settings.WideSpacing ? 1.3 : 1);
        var budget = (int)((Bounds.Height < 445 ? 76 : Bounds.Width < 600 ? 108 : 180) / scale);
        _excerpt = document.Excerpt(_session.Index, budget);
        var inlines = ContextText.Inlines!;
        inlines.Clear();
        var prefix = _excerpt.Start > sentence.Start ? "… " : "";
        if (_excerpt.Start == sentence.Start && _session.Current.Kind != TokenKind.Text)
        {
            // Keep source indentation visible, while bounding whitespace on generated files.
            var offset = words[sentence.Start].Offset;
            var start = document.Source.AsSpan(0, offset).LastIndexOf('\n') + 1;
            prefix = document.Source[Math.Max(start, offset - 12)..offset];
        }
        _contextOffset = words[_excerpt.Start].Offset - prefix.Length;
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
            if (i == _session.Index)
            {
                run.Background = colors.Selection;
                run.FontWeight = FontWeight.SemiBold;
            }
            inlines.Add(run);
        }
        if (_excerpt.End < sentence.End) inlines.Add(new Run(" …"));
        ContextArea.Offset = default;
        // Font enlargement and landscape can leave only one line of space. Bring the highlighted
        // word into view after reflow, keeping the scroll position stable while the reader reviews it.
        Dispatcher.UIThread.Post(ScrollToCurrent, DispatcherPriority.Loaded);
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
        if (target == CurrentWord) return CurrentWord.WordBounds.Contains(point) ? _session.Index : null;
        var hit = ContextText.TextLayout.HitTestPoint(point);
        if (!hit.IsInside) return null;
        var offset = hit.CharacterHit.FirstCharacterIndex + _contextOffset;
        for (var i = _excerpt.Start; i < _excerpt.End; i++)
        {
            var word = _session.Document.Tokens[i];
            if (word.Offset <= offset && offset < word.End) return i;
        }
        return null;
    }

    private void WordTapped(object? sender, TappedEventArgs e)
    {
        if (!_settings.Definitions || _session is null) return;
        if (HitWord(sender, e.GetPosition((Visual?)sender)) is not { } index) return;
        if (_session.Playing) Pause();
        Request(index, false);
    }

    private void WordHovered(object? sender, PointerEventArgs e)
    {
        if (!_settings.Definitions || e.Pointer.Type != PointerType.Mouse || _session is not { Playing: false }) return;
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
        var sentence = _session.Sentence;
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

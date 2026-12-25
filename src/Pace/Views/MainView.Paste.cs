using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Pace.Views;

public partial class MainView
{
    // A wrapping TextBox shapes its entire contents even when only a few lines
    // are visible. Keep a large paste editable in small, source-backed pieces.
    private const int EditorLimit = 4096;
    private List<ReadOnlyMemory<char>>? _parts;
    private int _part;
    private string? _originalPaste;

    private void PasteChanged()
    {
        var text = PasteInput.Text ?? "";
        if (_parts is not null && !_parts[_part].Span.SequenceEqual(text))
        {
            _originalPaste = null;
            _parts[_part] = text.AsMemory();
        }
        StartButton.IsEnabled = !string.IsNullOrWhiteSpace(text) || _parts?.Exists(part => !part.Span.IsWhiteSpace()) == true;
    }

    private async void PasteFromClipboard(object? sender, RoutedEventArgs e)
    {
        if (e is not PastingFromClipboardEventArgs { Clipboard: { } clipboard }) return;
        e.Handled = true;
        var version = _dialogVersion;
        string? text;
        try { text = await clipboard.TryGetTextAsync(); }
        catch (Exception) { return; }
        if (version != _dialogVersion || string.IsNullOrEmpty(text)) return;
        if (text.Length > EditorLimit) InsertLongPaste(text);
        else PasteInput.SelectedText = text;
    }

    // Intercept before TextBox moves its caret, which forces a full layout.
    private void InsertLongPaste(string text)
    {
        var current = PasteInput.Text.AsSpan();
        var start = Math.Min(PasteInput.SelectionStart, PasteInput.SelectionEnd);
        var end = Math.Max(PasteInput.SelectionStart, PasteInput.SelectionEnd);
        if (start != 0 || end != current.Length) text = string.Concat(current[..start], text, current[end..]);
        if (_parts is not null)
        {
            _parts[_part] = text.AsMemory();
            _originalPaste = null;
            text = PastedText();
        }
        SplitPaste(text);
    }

    private void SplitPaste(string text)
    {
        _originalPaste = text;
        _parts = [];
        var rest = text.AsMemory();
        const int size = 1024;
        while (rest.Length > size)
        {
            // Prefer a word boundary. If the line is unbroken, keep surrogate
            // pairs and CRLF together. No separator is added between parts.
            var split = rest.Span[..size].LastIndexOfAny(' ', '\t', '\n') + 1;
            if (split < size / 2)
                split = char.IsHighSurrogate(rest.Span[size - 1]) || rest.Span[size - 1] == '\r' ? size - 1 : size;
            _parts.Add(rest[..split]);
            rest = rest[split..];
        }
        _parts.Add(rest);
        PastePages.IsVisible = true;
        StartButton.Content = "Read all parts";
        ShowPart(0);
    }

    private void ChangePart(object? sender, RoutedEventArgs e) => ShowPart(_part + (sender == EarlierPart ? -1 : 1));

    private void ShowPart(int index)
    {
        _part = index;
        PasteInput.Text = _parts![index].ToString();
        PasteInput.CaretIndex = 0;
        PartLabel.Text = $"Part {index + 1:N0} of {_parts.Count:N0}";
        EarlierPart.IsEnabled = index > 0;
        LaterPart.IsEnabled = index + 1 < _parts.Count;
    }

    private string PastedText()
    {
        if (_originalPaste is not null) return _originalPaste;
        if (_parts is null) return PasteInput.Text ?? "";
        return string.Create(_parts.Sum(p => p.Length), _parts, static (output, parts) =>
        {
            foreach (var part in parts)
            {
                part.Span.CopyTo(output);
                output = output[part.Length..];
            }
        });
    }

    private void ClearPaste()
    {
        _parts = null;
        _originalPaste = PasteInput.Text = null;
        PastePages.IsVisible = false;
        StartButton.Content = "Start reading";
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Pace.Core;

namespace Pace.Views;

public partial class MainView : UserControl
{
    private const string SampleText = """
        Somewhere beyond the last houses, the path slipped into the trees. A little way up the hill, a stream crossed the trail. I stopped to listen.

        At first I heard only water. Then came a woodpecker, the wind in the branches, and the distant sound of a train. How much of the world goes unnoticed when we hurry through it?

        I folded my map and put it away. Willow Bridge was 2 km farther along the river path.
        """;

    private readonly SettingsStore _store;
    private ReaderSettings _settings;
    private TopLevel? _top;
    private enum Dialog { Paste, Link, Settings, Loading }
    private int _dialogVersion;
    private CancellationTokenSource? _import;
    public LinkReader Links { get; set; } = new(webBase: (Application.Current as App)?.WebBase);
    private readonly DispatcherTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(4) };

    public MainView() : this((Application.Current as App)?.Store ?? FileSettingsStore.ForDesktop(),
        (Application.Current as App)?.Motion, Application.Current is App { MobileLayout: true })
    { }

    public MainView(SettingsStore store, IMotionSource? motion = null, bool mobileLayout = false)
    {
        _store = store;
        _settings = store.Load();
        if (mobileLayout && _settings.WordScale > ReaderSettings.MaxScale)
            _settings = _settings with { WordScale = ReaderSettings.MaxScale };
        InitializeComponent();
        Reader.MobileLayout = mobileLayout;
        Reader.Motion = motion;
        Preferences.Configure(mobileLayout);
        ApplySettings(_settings);
        Reader.ProgressChanged += value => ProgressText.Text = value;
        Reader.SpeedChanged += speed => SaveSettings(_settings with { WordsPerMinute = speed });
        Preferences.Saved += settings =>
        {
            CloseDialog();
            SaveSettings(settings);
        };
        PasteInput.TextChanging += (_, _) => PasteChanged();
        PasteInput.PastingFromClipboard += PasteFromClipboard;
        PasteInput.AddHandler(TextInputEvent, (_, e) =>
        {
            // Some virtual keyboards deliver a paste as one text input event.
            if (e.Text is { Length: > EditorLimit } text)
            {
                InsertLongPaste(text);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        LinkInput.TextChanged += (_, _) =>
        {
            ReadLinkButton.IsEnabled = !string.IsNullOrWhiteSpace(LinkInput.Text);
            if (LinkPanel.IsVisible && LinkError.IsVisible) SetLinkState(false);
        };
        _messageTimer.Tick += (_, _) => HideMessage();
        MainContent.AddHandler(DragDrop.DragOverEvent, DragOver);
        MainContent.AddHandler(DragDrop.DropEvent, Drop);
        SizeChanged += (_, _) => Resize();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        _top = top;
        top.BackRequested += OnBackRequested;
        top.AddHandler(KeyDownEvent, HandleKeyDown, RoutingStrategies.Tunnel);
        top.AddHandler(KeyUpEvent, HandleKeyUp, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_top is { } top)
        {
            top.BackRequested -= OnBackRequested;
            top.RemoveHandler(KeyDownEvent, HandleKeyDown);
            top.RemoveHandler(KeyUpEvent, HandleKeyUp);
            _top = null;
        }
        CancelImport();
        HideMessage();
        Pause();
        base.OnDetachedFromVisualTree(e);
    }

    private void Resize()
    {
        var wide = Bounds.Width >= 600;
        var shortScreen = Bounds.Height < 540;
        Header.Margin = wide && !shortScreen ? new(36, 22, 30, 0) : new(16, 8, 10, 0);
        SpeedIcon.IsVisible = Bounds.Width >= 370;
        HeaderSpeedText.FontSize = Bounds.Width < 350 ? 12 : 14;
        Welcome.FontSize = wide && !shortScreen ? 54 : Bounds.Width < 355 ? 36 : 42;
        Welcome.Margin = new(0, shortScreen ? 6 : 20, 0, 0);
        Introduction.FontSize = wide ? 18 : Bounds.Width < 355 ? 14 : 16;
        Illustration.MaxHeight = Math.Clamp(Bounds.Height - 300, 50, 205);
        Illustration.IsVisible = Bounds.Height >= 355;
        Introduction.IsVisible = Bounds.Height >= 315;
        OpenActions.Margin = new(0, shortScreen ? 16 : 32, 0, 0);
        MoreActions.Margin = new(0, shortScreen ? 4 : 16, 0, 0);
        DropHint.IsVisible = Home.IsVisible && wide && !shortScreen && !OperatingSystem.IsAndroid();
        PasteEditor.Height = Math.Clamp(Bounds.Height - 255, 100, 220);
    }

    public void Pause() => Reader.Pause();

    private void SetDocument(ReadingDocument? document)
    {
        HideMessage();
        var reading = document is not null;
        Home.IsVisible = Brand.IsVisible = HeaderSpeed.IsVisible = !reading;
        DocumentTitle.IsVisible = ProgressText.IsVisible = Reader.IsVisible = reading;
        FileTitle.Text = document?.Title;
        Reader.Load(document);
        Resize();
        Focus();
    }

    private void Back(object? sender, RoutedEventArgs e) => SetDocument(null);

    private void Sample(object? sender, RoutedEventArgs e) => SetDocument(new(SampleText, "The river path"));

    private async void OpenFile(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        Pause();
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Open a text or source file",
                AllowMultiple = false
            });
            if (files.Count > 0) await ReadFile(files[0]);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { ShowMessage("Couldn’t open the file picker. Try pasting the text."); }
    }

    private static void DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Drop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().FirstOrDefault() is { } file)
            await ReadFile(file);
    }

    private Task ReadFile(IStorageFile file) => ImportAsync(async cancellation =>
    {
        using (file)
        await using (var stream = await file.OpenReadAsync())
            return await ReadingDocument.FromStreamAsync(stream, file.Name, cancellation);
    });

    private async void ShowEditor(object? sender, RoutedEventArgs e)
    {
        var link = sender == LinkButton;
        ShowDialog(link ? Dialog.Link : Dialog.Paste);
        var version = _dialogVersion;
        var input = link ? LinkInput : PasteInput;
        try
        {
            if (_top?.Clipboard is not { } clipboard) return;
            var contents = await clipboard.TryGetTextAsync();
            if (version != _dialogVersion || !string.IsNullOrEmpty(input.Text) || contents is null) return;
            // Ctrl+V previews an entire URL in the link dialog. Nothing is sent until the
            // reader confirms, and the explicit Paste text action still accepts literal URLs.
            if (!link && e is KeyEventArgs && contents.Contains("://") && LinkReader.IsWebLink(contents))
            {
                ShowDialog(Dialog.Link);
                input = LinkInput;
            }
            if (input == LinkInput && !LinkReader.IsWebLink(contents)) return;
            if (input == PasteInput && contents.Length > EditorLimit)
            {
                SplitPaste(contents);
                return;
            }
            input.Text = input == LinkInput ? contents.Trim() : contents;
            input.SelectAll();
        }
        catch (Exception) { /* Browsers can deny clipboard access. The editor still accepts a manual paste. */ }
    }

    private async void StartPaste(object? sender, RoutedEventArgs e)
    {
        if (!StartButton.IsEnabled || _import is not null) return;
        var text = PastedText();
        CloseDialog();
        await ImportAsync(token => ReadingDocument.FromTextAsync(text, "Pasted text", token));
    }

    private void ShowSettings(object? sender, RoutedEventArgs e)
    {
        Preferences.Load(_settings, Reader.Motion?.Available == true);
        ShowDialog(Dialog.Settings);
        CloseButton.Focus();
    }

    private void ShowDialog(Dialog panel)
    {
        _dialogVersion++;
        HideMessage();
        Pause();
        Preferences.IsVisible = panel == Dialog.Settings;
        PastePanel.IsVisible = panel == Dialog.Paste;
        LinkPanel.IsVisible = panel is Dialog.Link or Dialog.Loading;
        LinkInput.IsVisible = panel == Dialog.Link;
        StartButton.IsEnabled = ReadLinkButton.IsEnabled = false;
        if (LinkPanel.IsVisible) SetLinkState(panel == Dialog.Loading);
        else DialogTitle.Text = panel == Dialog.Settings ? "Settings" : "Paste text";
        MainContent.IsEnabled = false;
        Overlay.IsVisible = true;
        if (panel is Dialog.Link or Dialog.Paste)
        {
            // The scroll viewer attaches its content during layout, after the first click.
            var version = _dialogVersion;
            Dispatcher.UIThread.Post(() =>
            {
                if (version == _dialogVersion && _import is null)
                    (panel == Dialog.Link ? LinkInput : PasteInput).Focus();
            }, DispatcherPriority.Loaded);
        }
    }

    private async void ReadLink(object? sender, RoutedEventArgs e)
    {
        var link = LinkInput.Text;
        if (string.IsNullOrWhiteSpace(link)) return;
        await ImportAsync(token => Links.OpenAsync(link, token), link: true);
    }

    private async Task ImportAsync(Func<CancellationToken, Task<ReadingDocument>> open, bool link = false)
    {
        if (_import is not null) return;
        Pause();
        using var request = _import = new CancellationTokenSource();
        ReadingDocument document;
        try
        {
            var pending = open(request.Token);
            if (!pending.IsCompleted)
            {
                if (link) SetLinkState(true);
                else ShowDialog(Dialog.Loading);
                CancelLinkButton.Focus();
            }
            document = await pending;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (_import != request) return;
            _import = null;
            if (link) SetLinkState(false, ex is InvalidDataException ? ex.Message : "Couldn’t open this page. Try pasting the text.");
            else
            {
                if (Overlay.IsVisible) CloseDialog();
                ShowMessage(ex is InvalidDataException ? ex.Message : "Couldn’t read this file. Choose a plain text or source file.");
            }
            return;
        }
        if (_import != request) return;
        _import = null;
        if (Overlay.IsVisible) CloseDialog();
        SetDocument(document);
    }

    private void SetLinkState(bool loading, string? error = null)
    {
        DialogTitle.Text = !loading ? "Open link" : LinkInput.IsVisible ? "Opening link…" : "Preparing text…";
        LinkHint.IsVisible = !loading && error is null;
        LinkInput.IsEnabled = ReadLinkButton.IsVisible = !loading;
        CancelLinkButton.IsVisible = LinkLoading.IsVisible = LinkLoading.IsIndeterminate = loading;
        PasteInsteadButton.IsVisible = LinkError.IsVisible = error is not null;
        LinkErrorText.Text = error;
    }

    private void CancelImport()
    {
        _dialogVersion++;
        var request = _import;
        _import = null;
        request?.Cancel();
        if (LinkPanel.IsVisible) SetLinkState(false);
    }

    private void Dismiss(object? sender, PointerPressedEventArgs e) => CloseDialog();

    private void CloseDialog(object? sender = null, RoutedEventArgs? e = null)
    {
        CancelImport();
        Overlay.IsVisible = false;
        MainContent.IsEnabled = true;
        ClearPaste();
        LinkInput.Text = null;
        Focus();
    }

    private void ApplySettings(ReaderSettings settings)
    {
        _settings = settings;
        Application.Current!.RequestedThemeVariant = settings.DarkTheme ? ThemeVariant.Dark : ThemeVariant.Light;
        HeaderSpeedText.Text = settings.AnalogSpeed ? "Base pace" : settings.AdaptiveTiming
            ? $"{settings.WordsPerMinute} WPM average" : $"{settings.WordsPerMinute} WPM";
        AutomationProperties.SetName(HeaderSpeed, settings.AnalogSpeed ? "Base pace" :
            settings.AdaptiveTiming ? "Average reading speed" : "Reading speed");
        Reader.ApplySettings(settings);
    }

    private void SaveSettings(ReaderSettings settings)
    {
        ApplySettings(settings);
        if (!_store.Save(settings)) ShowMessage("Settings applied, but couldn’t be saved on this device.");
    }

    private void ShowMessage(string text)
    {
        _messageTimer.Stop();
        MessageText.Text = text;
        Message.IsVisible = true;
        _messageTimer.Start();
    }

    private void HideMessage()
    {
        _messageTimer.Stop();
        Message.IsVisible = false;
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (Overlay.IsVisible) CloseDialog();
        else if (Reader.IsVisible && !Reader.DismissDefinition()) SetDocument(null);
        else if (Home.IsVisible) return;
        e.Handled = true;
    }

    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        // Android maps the physical Back key to Escape *and* raises BackRequested on key-up.
        if (e.Key == Key.Escape && !OperatingSystem.IsAndroid()) OnBackRequested(sender, e);
        else if (Overlay.IsVisible)
        {
            if (PastePanel.IsVisible && e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                StartPaste(sender, e);
                e.Handled = true;
            }
            else if (LinkInput.IsFocused && e.Key == Key.Enter)
            {
                ReadLink(sender, e);
                e.Handled = true;
            }
        }
        else if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta && e.Key is Key.O or Key.V or Key.L)
        {
            if (e.Key == Key.O) OpenFile(sender, e);
            else ShowEditor(e.Key == Key.L ? LinkButton : PasteButton, e);
            e.Handled = true;
        }
        else if (Reader.IsVisible && e.KeyModifiers == KeyModifiers.None)
        {
            if (e.Key == Key.Space) Reader.SpaceDown();
            else if (e.Key is Key.Left or Key.Right && e.Source is not Slider) Reader.Jump(e.Key == Key.Right);
            else return;
            e.Handled = true;
        }
    }

    private void HandleKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !Reader.IsVisible || Overlay.IsVisible) return;
        Reader.SpaceUp();
        e.Handled = true;
    }
}

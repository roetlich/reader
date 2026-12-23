using Avalonia;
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

        I folded my map and put it away. For the rest of the morning, I followed the river.
        """;

    private readonly SettingsStore _store;
    private ReaderSettings _settings;
    private TopLevel? _top;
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
        PasteInput.TextChanged += (_, _) => StartButton.IsEnabled = !string.IsNullOrWhiteSpace(PasteInput.Text);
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
        HideMessage();
        Pause();
        base.OnDetachedFromVisualTree(e);
    }

    private void Resize()
    {
        var wide = Bounds.Width >= 600;
        var shortScreen = Bounds.Height < 540;
        Header.Margin = wide && !shortScreen ? new(36, 22, 30, 0) : new(16, 8, 10, 0);
        Welcome.FontSize = wide && !shortScreen ? 54 : Bounds.Width < 355 ? 36 : 42;
        Welcome.Margin = new(0, shortScreen ? 6 : 20, 0, 0);
        Introduction.FontSize = wide ? 18 : Bounds.Width < 355 ? 14 : 16;
        Illustration.MaxHeight = Math.Clamp(Bounds.Height - 300, 50, 205);
        Illustration.IsVisible = Bounds.Height >= 355;
        Introduction.IsVisible = Bounds.Height >= 315;
        OpenActions.Margin = new(0, shortScreen ? 16 : 32, 0, 0);
        SampleButton.Margin = new(0, shortScreen ? 4 : 16, 0, 0);
        DropHint.IsVisible = Home.IsVisible && wide && !shortScreen && !OperatingSystem.IsAndroid();
        PasteInput.Height = Math.Clamp(Bounds.Height - 255, 64, 220);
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

    private async Task ReadFile(IStorageFile file)
    {
        Pause();
        try
        {
            using (file)
            await using (var stream = await file.OpenReadAsync())
                SetDocument(await ReadingDocument.FromStreamAsync(stream, file.Name));
        }
        catch (InvalidDataException ex) { ShowMessage(ex.Message); }
        catch (Exception) { ShowMessage("Couldn’t read this file. Choose a plain text or source file."); }
    }

    private async void Paste(object? sender, RoutedEventArgs e)
    {
        ShowDialog(false);
        StartButton.IsEnabled = false;
        PasteInput.Focus();
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                var contents = await clipboard.TryGetTextAsync();
                if (Overlay.IsVisible && PastePanel.IsVisible && string.IsNullOrEmpty(PasteInput.Text))
                {
                    PasteInput.Text = contents;
                    PasteInput.SelectAll();
                }
            }
        }
        catch (Exception) { /* Browsers can deny clipboard access. The editor still accepts a manual paste. */ }
    }

    private void StartPaste(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PasteInput.Text)) return;
        var text = PasteInput.Text;
        CloseDialog();
        try { SetDocument(new(text, "Pasted text")); }
        catch (InvalidDataException ex) { ShowMessage(ex.Message); }
    }

    private void ShowSettings(object? sender, RoutedEventArgs e)
    {
        Preferences.Load(_settings, Reader.Motion?.Available == true);
        ShowDialog(true);
        CloseButton.Focus();
    }

    private void ShowDialog(bool settings)
    {
        HideMessage();
        Pause();
        Preferences.IsVisible = settings;
        PastePanel.IsVisible = !settings;
        DialogTitle.Text = settings ? "Settings" : "Paste text";
        MainContent.IsEnabled = false;
        Overlay.IsVisible = true;
    }

    private void Dismiss(object? sender, PointerPressedEventArgs e) => CloseDialog();

    private void CloseDialog(object? sender = null, RoutedEventArgs? e = null)
    {
        Overlay.IsVisible = false;
        MainContent.IsEnabled = true;
        PasteInput.Clear();
        Focus();
    }

    private void ApplySettings(ReaderSettings settings)
    {
        _settings = settings;
        Application.Current!.RequestedThemeVariant = settings.DarkTheme ? ThemeVariant.Dark : ThemeVariant.Light;
        HeaderSpeedText.Text = $"{settings.WordsPerMinute} WPM";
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
        }
        else if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta && e.Key is Key.O or Key.V)
        {
            if (e.Key == Key.O) OpenFile(sender, e);
            else Paste(sender, e);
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

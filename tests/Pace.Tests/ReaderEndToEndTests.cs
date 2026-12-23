using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pace.Core;
using Pace.Tests;
using Pace.Views;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace Pace.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().WithInterFont().UseSkia()
        .UseHeadless(new() { UseHeadlessDrawing = false, ShouldRenderOnUIThread = true });
}

[Trait("Category", "e2e")]
public sealed class ReaderEndToEndTests
{
    [AvaloniaFact]
    public async Task PasteHoldReleaseAwayFromButtonAndJumpWithTouchAndSpace()
    {
        using var app = new ReaderWindow();
        var window = app.Window;
        await window.Clipboard!.SetTextAsync("Quiet water. A long river snakes slowly toward the distant bay. Last.");
        app.Tap("PasteButton");
        app.Tap("StartButton");
        Assert.Equal("Quiet", app.Word);
        Assert.Equal("Quiet water.", app.Sentence);
        app.Tap("NextButton");
        Assert.Equal("A", app.Word);

        var play = app.Center("PlayButton");
        Assert.True(play.Y > window.ClientSize.Height - 80);
        Assert.True(app.Center("SpeedSlider").Y < play.Y);
        using var finger = window.TouchBegin(play);
        Assert.False(app.Visible("ContextText"));
        await app.UntilAsync(() => app.Word != "A");
        window.TouchEnd(finger, new(12, 100));
        Assert.True(app.Visible("ContextText"));
        Assert.Contains(app.Word, app.Sentence);
        app.Tap("PreviousButton");
        Assert.Equal("A", app.Word);
        app.Tap("PreviousButton");
        Assert.Equal("Quiet", app.Word);
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.False(app.Visible("ContextText"));
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.True(app.Visible("ContextText"));
        app.Tap("BackButton");
        Assert.True(app.Visible("OpenButton"));
    }

    [AvaloniaFact]
    public void OpeningSettingsWhilePlayingPausesAndCancelDiscardsChanges()
    {
        var settings = new MemorySettings();
        settings.Save(new(HoldToRead: false, WordsPerMinute: 170));
        using var app = new ReaderWindow(settings);
        app.Tap("SampleButton");
        app.Tap("PlayButton");
        Assert.False(app.Visible("ContextText"));
        app.Tap("SettingsButton");
        app.Tap("HoldSwitch");
        app.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(app.Visible("Overlay"));
        Assert.True(app.Visible("ContextText"));
        Assert.False(settings.Load().HoldToRead);
        app.Tap("PlayButton");
        Assert.False(app.Visible("ContextText"));
    }

    [AvaloniaFact]
    public async Task ACancelledPasteLeavesTheCurrentSentenceAndPositionIntact()
    {
        using var app = new ReaderWindow();
        app.Tap("SampleButton");
        app.Tap("NextButton");
        var sentence = app.Sentence;
        await app.Window.Clipboard!.SetTextAsync("Another document.");
        app.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        app.Window.KeyReleaseQwerty(PhysicalKey.V, RawInputModifiers.Control);
        Assert.Equal("Another document.", app.Get<TextBox>("PasteInput").Text);
        app.Tap("CloseButton");
        Assert.Equal(sentence, app.Sentence);
        Assert.Equal("A", app.Word);
    }

    [AvaloniaFact]
    public async Task PastingALinkPreviewsItAndEnterLoadsANavigableArticle()
    {
        var page = new DelayedRequest();
        using var http = new HttpClient(page);
        using var app = new ReaderWindow();
        app.View.Links = new(http);
        const string address = "https://example.org/trail";
        await app.Window.Clipboard!.SetTextAsync(address);
        app.Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
        app.Window.KeyReleaseQwerty(PhysicalKey.V, RawInputModifiers.Control);
        await app.UntilAsync(() => app.Get<TextBox>("LinkInput").IsFocused);
        Assert.Equal(address, app.Get<TextBox>("LinkInput").Text);
        Assert.Equal(0, page.Calls);
        app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(1, page.Calls);
        Assert.True(app.Get<ProgressBar>("LinkLoading").IsIndeterminate);
        Assert.False(app.Visible("ReadLinkButton"));
        page.Complete("<nav>Menu</nav><article><h1>On foot</h1><p>First paragraph.</p><p>Second paragraph.</p></article>");
        await app.UntilAsync(() => app.Visible("CurrentWord"));
        Assert.Equal("On foot", app.Get<TextBlock>("FileTitle").Text);
        Assert.Equal("First", app.Word);
        app.Tap("NextButton");
        Assert.Equal("Second paragraph.", app.Sentence);
        app.Tap("BackButton");
        app.Tap("PasteButton");
        Assert.Equal(address, app.Get<TextBox>("PasteInput").Text);
    }

    [AvaloniaFact]
    public async Task CancellingALinkKeepsTheOldPositionAndIgnoresALateResponse()
    {
        using var app = new ReaderWindow();
        app.Tap("SampleButton");
        app.Tap("NextButton");
        var before = app.Sentence;
        var first = new DelayedRequest();
        var second = new DelayedRequest();
        using var firstHttp = new HttpClient(first);
        using var secondHttp = new HttpClient(second);
        async Task Open(HttpClient http, string url)
        {
            app.View.Links = new(http);
            await app.Window.Clipboard!.SetTextAsync(url);
            app.Window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Control);
            app.Window.KeyReleaseQwerty(PhysicalKey.L, RawInputModifiers.Control);
            app.Tap("ReadLinkButton");
            Assert.True(app.Visible("LinkLoading"));
        }

        await Open(firstHttp, "https://example.org/first");
        app.Tap("CancelLinkButton");
        Assert.True(first.Cancelled);
        Assert.Equal(before, app.Sentence);
        Assert.Equal("A", app.Word);
        await Open(secondHttp, "https://example.org/second");
        first.Complete("<p>Stale article.</p>");
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.True(app.Visible("LinkLoading"));
        second.Complete("<p>Replacement article.</p>");
        await app.UntilAsync(() => !app.Visible("Overlay"));
        Assert.Equal("Replacement article.", app.Sentence);
    }

    [AvaloniaFact]
    public async Task AnUnsupportedLinkCanBeCorrectedOrReplacedWithPastedTextOnASmallPhone()
    {
        using var app = new ReaderWindow(width: 320, height: 480, mobileLayout: true);
        using var http = new HttpClient(new ResponseHandler((_, _) => new(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent("<nav>Menu only</nav>", System.Text.Encoding.UTF8, "text/html")
        }));
        app.View.Links = new(http);
        await app.Window.Clipboard!.SetTextAsync("The pasted article.");
        app.Tap("LinkButton");
        var field = app.Get<TextBox>("LinkInput");
        Assert.True(string.IsNullOrEmpty(field.Text));
        field.Text = "not a link";
        await app.UntilAsync(() => app.Get<Button>("ReadLinkButton").IsEnabled);
        app.Tap("ReadLinkButton");
        Assert.Contains("valid", app.Get<TextBlock>("LinkErrorText").Text);
        field.Text = "https://example.org/menu";
        await app.UntilAsync(() => !app.Visible("LinkError"));
        app.Tap("ReadLinkButton");
        await app.UntilAsync(() => app.Visible("LinkError"));
        Assert.Contains("readable article", app.Get<TextBlock>("LinkErrorText").Text);
        Assert.False(app.Visible("LinkLoading"));
        Assert.Equal("https://example.org/menu", field.Text);
        app.Tap("PasteInsteadButton");
        app.Tap("StartButton");
        Assert.Equal("The pasted article.", app.Sentence);
    }

    [AvaloniaFact]
    public void ToggleAndSpeedSurviveRestartAndKeyRepeatDoesNotToggleTwice()
    {
        var settings = new MemorySettings();
        using (var app = new ReaderWindow(settings))
        {
            app.Tap("SettingsButton");
            app.Tap("HoldSwitch");
            app.Tap("SaveButton");
            app.Tap("SampleButton");
            app.Tap("Faster");
            app.Tap("PlayButton");
            Assert.False(app.Visible("ContextText"));
        }
        using var reopened = new ReaderWindow(settings);
        reopened.Tap("SampleButton");
        Assert.Equal(210, reopened.Get<Slider>("SpeedSlider").Value);
        reopened.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        reopened.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        reopened.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.False(reopened.Visible("ContextText"));
        reopened.Tap("PlayButton");
        Assert.True(reopened.Visible("ContextText"));
    }

    [AvaloniaFact]
    public void DesktopZoomEnlargesRenderedWordsAndKeepsTheirAnchorDuringReading()
    {
        var settings = new MemorySettings();
        settings.Save(new(WordScale: 150, LandscapeControls: ControlSide.Left));
        using var app = new ReaderWindow(settings, 1200, 860);
        app.Tap("SampleButton");
        var originalSize = app.FocusInk().Height;
        app.Tap("SettingsButton");
        Assert.False(app.Visible("LandscapeSetting"));
        Assert.False(app.Visible("SidePicker"));
        app.Tap("AppearanceButton");
        Assert.Equal(150, app.Get<Slider>("SentenceSize").Maximum);
        Assert.True(app.Get<Slider>("WordSize").Focus());
        app.Window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(PhysicalKey.End, RawInputModifiers.None);
        app.Tap("SaveButton");
        Assert.Equal(300, settings.Load().WordScale);
        Assert.Equal(ControlSide.Left, settings.Load().LandscapeControls);
        var large = app.FocusInk();
        Assert.True(large.Height > originalSize * 1.6, $"Old: {originalSize}, enlarged: {large.Height}");
        var target = app.Center("CurrentWord");
        Assert.InRange(Point.Distance(large.Center, target), 0, 2);

        // A one-letter word, punctuation, the paused excerpt and the play/pause layout must not
        // move the fixed point in window coordinates, even at the maximum desktop setting.
        app.Tap("NextButton");
        Assert.Equal("A", app.Word);
        Assert.InRange(Point.Distance(app.FocusInk().Center, target), 0, 2);
        app.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.InRange(Point.Distance(app.FocusInk().Center, target), 0, 2);
        app.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Tap("PreviousButton");
        Assert.Equal(large, app.FocusInk());
    }

    [AvaloniaFact]
    public void MobileKeepsTheHandednessAndIndependentSizeControls()
    {
        using var app = new ReaderWindow(mobileLayout: true);
        app.Tap("SettingsButton");
        Assert.True(app.Visible("SidePicker"));
        app.Tap("AppearanceButton");
        Assert.Equal(150, app.Get<Slider>("WordSize").Maximum);
        Assert.Equal(150, app.Get<Slider>("SentenceSize").Maximum);
    }

    [AvaloniaFact]
    public void LandscapeRespectsHandednessAndKeepsWordAwayFromControls()
    {
        foreach (var side in new[] { ControlSide.Left, ControlSide.Right })
        {
            var store = new MemorySettings();
            store.Save(new(LandscapeControls: side, Font: ReaderFont.OpenDyslexic, WideSpacing: true));
            using var app = new ReaderWindow(store, 812, 375, mobileLayout: true);
            app.Tap("SampleButton");
            var button = app.Center("PlayButton");
            Assert.True(side == ControlSide.Left ? button.X < 150 : button.X > 662);
            Assert.True(Math.Abs(app.Center("CurrentWord").X - button.X) > 210);
            using var frame = app.Window.CaptureRenderedFrame();
            Assert.NotNull(frame);
        }
    }

    [AvaloniaFact]
    public async Task WithoutAFrameNoTimerAdvancesAndRepeatedWordsEachNeedTheirOwnFrame()
    {
        using var app = new ReaderWindow();
        await app.Window.Clipboard!.SetTextAsync("Yes yes yes. End.");
        app.Tap("PasteButton");
        app.Tap("StartButton");
        var word = app.Get<FocusWord>("CurrentWord");
        word.IsVisible = false; // A stalled surface cannot replay its draw list.
        app.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await Task.Delay(690, TestContext.Current.CancellationToken);
        Assert.Equal("1 / 4", app.Get<TextBlock>("ProgressText").Text);
        word.IsVisible = true;
        await app.UntilAsync(() => app.Get<TextBlock>("ProgressText").Text == "2 / 4");
        Assert.Equal("yes", app.Word);
        app.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await Task.Delay(490, TestContext.Current.CancellationToken);
        Assert.Equal("2 / 4", app.Get<TextBlock>("ProgressText").Text);
    }

    [AvaloniaFact]
    public async Task TappingAContextWordUsesTheSentenceAndANavigationCancelsTheResult()
    {
        using var app = new ReaderWindow();
        var responses = new Queue<string>();
        using var http = new HttpClient(new ResponseHandler((request, _) =>
        {
            responses.Enqueue(request.RequestUri!.AbsolutePath);
            return new(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"entries":[{"partOfSpeech":"noun","senses":[{"definition":"A school."}]}],
                     "source":{"url":"https://en.wiktionary.org/wiki/Schule"}}
                    """)
            };
        }));
        await app.Window.Clipboard!.SetTextAsync("Die alte Schule liegt in der Nähe des Hauses. Noch ein Satz.");
        app.Tap("PasteButton");
        app.Tap("StartButton");
        app.Get<ReaderView>("Reader").Dictionary = new(http);
        var sentence = app.Get<TextBlock>("ContextText");
        var point = sentence.TranslatePoint(sentence.TextLayout.HitTestTextPosition(10).Center, app.Window)!.Value;
        using var touch = app.Window.TouchBegin(point);
        app.Window.TouchEnd(touch, point);
        await app.UntilAsync(() => app.Visible("DefinitionBody"));
        Assert.Equal("/api/v1/entries/de/Schule", Assert.Single(responses));
        Assert.Equal("A school.", app.Get<TextBlock>("DefinitionBody").Text);
        app.Window.MouseMove(app.Center("CurrentWord"));
        app.Tap("NextButton");
        await Task.Delay(450, TestContext.Current.CancellationToken);
        Assert.Single(responses);
        Assert.False(app.Visible("DefinitionBody"));
        Assert.Equal("Noch", app.Word);
    }

    [AvaloniaFact]
    public async Task DefinitionShowsProgressUntilTheResultAndDismissesOnFailureOrNavigation()
    {
        using var app = new ReaderWindow(width: 1000, height: 820);
        app.Tap("SampleButton");
        var requests = new DelayedRequest();
        using var http = new HttpClient(requests);
        app.Get<ReaderView>("Reader").Dictionary = new(http);
        var ink = app.FocusInk();
        app.Tap("CurrentWord");
        Assert.True(app.Get<ProgressBar>("DefinitionLoading").IsIndeterminate);
        Assert.Contains("Somewhere", app.Get<TextBlock>("DefinitionTitle").Text);
        Assert.False(app.Visible("DefinitionBody"));
        Assert.False(app.Visible("DefinitionCredits"));
        Assert.Equal(ink, app.FocusInk());

        requests.Complete();
        await app.UntilAsync(() => app.Visible("DefinitionBody"));
        Assert.Equal("An unspecified place.", app.Get<TextBlock>("DefinitionBody").Text);
        Assert.True(app.Visible("DefinitionCredits"));
        Assert.False(app.Visible("DefinitionLoading"));
        Assert.Equal(ink, app.FocusInk());
        app.Tap("CloseDefinitionButton");

        app.Window.MouseMove(app.Center("CurrentWord"));
        await app.UntilAsync(() => app.Visible("DefinitionLoading"));
        Assert.False(app.Visible("DefinitionBody"));
        requests.Fail();
        await app.UntilAsync(() => !app.Visible("DefinitionCard"));
        app.Tap("CurrentWord");
        Assert.True(app.Visible("DefinitionLoading"));
        app.Tap("NextButton");
        Assert.True(requests.Cancelled);
        Assert.False(app.Visible("DefinitionCard"));
        requests.Complete();
    }

    [AvaloniaFact]
    public async Task ACancelledRequestCannotClearTheNextLoadingIndicator()
    {
        using var app = new ReaderWindow();
        app.Tap("SampleButton");
        var first = new DelayedRequest();
        var second = new DelayedRequest();
        using var firstHttp = new HttpClient(first);
        using var secondHttp = new HttpClient(second);
        var reader = app.Get<ReaderView>("Reader");
        reader.Dictionary = new(firstHttp);
        app.Tap("CurrentWord");
        app.Tap("CloseDefinitionButton");
        Assert.True(first.Cancelled);
        Assert.False(app.Visible("DefinitionLoading"));
        reader.Dictionary = new(secondHttp);
        app.Tap("CurrentWord");
        first.Fail();
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.True(app.Visible("DefinitionLoading"));
        second.Complete();
        await app.UntilAsync(() => app.Visible("DefinitionBody"));
    }

    private sealed class DelayedRequest : HttpMessageHandler
    {
        private TaskCompletionSource<HttpResponseMessage> _response = null!;
        private CancellationToken _token;
        public bool Cancelled => _token.IsCancellationRequested;
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            _response = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _token = cancellationToken;
            return _response.Task;
        }

        public void Complete(string? html = null) => _response.SetResult(new(System.Net.HttpStatusCode.OK)
        {
            Content = html is not null ? new StringContent(html, System.Text.Encoding.UTF8, "text/html") : new StringContent("""
                {"entries":[{"partOfSpeech":"adverb","senses":[{"definition":"An unspecified place."}]}],
                 "source":{"url":"https://en.wiktionary.org/wiki/somewhere"}}
                """)
        });

        public void Fail() => _response.SetException(new HttpRequestException("Offline"));
    }

    [AvaloniaFact]
    public void MotionIsOptInScopedToPlaybackAndCannotMoveTheWord()
    {
        var sensor = new TestSensor();
        using var app = new ReaderWindow(motion: sensor);
        app.Tap("SampleButton");
        var play = app.Center("PlayButton");
        using var finger = app.Window.TouchBegin(play);
        Assert.Null(sensor.Report);
        app.Window.TouchEnd(finger, play);

        app.Tap("SettingsButton");
        app.Tap("MotionSwitch");
        app.Tap("SaveButton");
        Assert.Null(sensor.Report);
        var center = app.Center("CurrentWord");
        using var hold = app.Window.TouchBegin(play);
        Assert.NotNull(sensor.Report);
        using var before = app.Window.CaptureRenderedFrame();
        sensor.Report(new(new(0, 0, 1), new(-3, 2, 0), 90));
        using var frame = app.Window.CaptureRenderedFrame();
        Assert.Equal(center, app.Center("CurrentWord"));
        // Verify that the first sample actually paints at the edge, while the central text stays put.
        Assert.NotEqual(Pixels(before!, 0, 34), Pixels(frame!, 0, 34));
        Assert.Equal(Pixels(before!, 55, 280), Pixels(frame!, 55, 280));
        app.Window.TouchEnd(hold, play);
        Assert.Null(sensor.Report);
    }

    private static byte[] Pixels(Avalonia.Media.Imaging.WriteableBitmap frame, int left, int width)
    {
        using var data = frame.Lock();
        var pixels = new byte[width * 4 * 400];
        for (var y = 0; y < 400; y++)
            System.Runtime.InteropServices.Marshal.Copy(data.Address + data.RowBytes * (100 + y) + left * 4,
                pixels, y * width * 4, width * 4);
        return pixels;
    }

    private sealed class TestSensor : IMotionSource
    {
        public Action<MotionSample>? Report { get; private set; }
        public bool Available => true;
        public void Start(Action<MotionSample> report) => Report = report;
        public void Stop() => Report = null;
    }

    private sealed class MemorySettings : SettingsStore
    {
        private string? _json;
        protected override string? Read() => _json;
        protected override void Write(string json) => _json = json;
    }

    private sealed class ReaderWindow : IDisposable
    {
        public Window Window { get; }
        public MainView View => (MainView)Window.Content!;
        public string Word => Get<FocusWord>("CurrentWord").Word;
        public string? Sentence => Get<TextBlock>("ContextText").Inlines!.Text;

        public ReaderWindow(SettingsStore? store = null, int width = 390, int height = 844, IMotionSource? motion = null, bool mobileLayout = false)
        {
            Window = new() { Width = width, Height = height, Content = new MainView(store ?? new MemorySettings(), motion, mobileLayout) };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public T Get<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>()
            .Single(c => c.Name == name && c.IsEffectivelyVisible);

        public bool Visible(string name) => Window.GetVisualDescendants().OfType<Control>()
            .Any(c => c.Name == name && c.IsEffectivelyVisible);

        public Point Center(string name)
        {
            var element = Get<Control>(name);
            return element.TranslatePoint(new Rect(element.Bounds.Size).Center, Window)!.Value;
        }

        public Rect FocusInk()
        {
            using var frame = Window.CaptureRenderedFrame()!;
            var word = Get<FocusWord>("CurrentWord");
            var area = new Rect(word.TranslatePoint(default, Window)!.Value, word.Bounds.Size);
            return FocusWordRenderingTests.AccentBounds(frame, area);
        }

        public void Tap(string name)
        {
            var point = Center(name);
            using var touch = Window.TouchBegin(point);
            Window.TouchEnd(touch, point);
        }

        public async Task UntilAsync(Func<bool> condition)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            while (!condition()) await Task.Delay(16, timeout.Token);
        }

        public void Dispose() => Window.Close();
    }
}

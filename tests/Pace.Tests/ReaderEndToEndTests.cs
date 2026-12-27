using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform;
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
public sealed partial class ReaderEndToEndTests
{
    private static readonly ReaderSettings Classic = new(SeamlessReading: false, AnalogSpeed: false);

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
        settings.Save(Classic with { HoldToRead = false, WordsPerMinute = 170 });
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
    public async Task LongPastesStayEditableAndReadEveryPartIncludingTheLastSentence()
    {
        using var app = new ReaderWindow(mobileLayout: true);
        var text = "First. " + string.Concat(Enumerable.Repeat("café ", 1600)) + "done.\r\nLast sentence.";
        await app.Window.Clipboard!.SetTextAsync(text);
        app.Tap("PasteButton");
        var editor = app.Get<TextBox>("PasteInput");
        Assert.StartsWith("First.", editor.Text);
        Assert.True(editor.Text!.Length < text.Length);
        app.Tap("LaterPart");
        editor.Text = "middle. " + editor.Text;
        app.Tap("EarlierPart");
        Assert.StartsWith("First.", editor.Text);
        app.Tap("LaterPart");
        Assert.StartsWith("middle.", editor.Text);
        app.Tap("StartButton");
        Assert.Equal($"1 / {1605:N0}", app.Get<TextBlock>("ProgressText").Text);
        app.Tap("NextButton");
        app.Tap("NextButton");
        Assert.Equal("café", app.Word);
        app.Tap("NextButton");
        Assert.Equal("Last sentence.", app.Sentence);
        app.Tap("BackButton");
        await app.Window.Clipboard!.SetTextAsync("Short paste.");
        app.Tap("PasteButton");
        Assert.False(app.Visible("PastePages"));
        app.Tap("StartButton");
        Assert.Equal("Short paste.", app.Sentence);
    }

    [AvaloniaFact]
    public async Task ManualPasteInAnOpenDialogKeepsTheRestOfTheText()
    {
        using var app = new ReaderWindow();
        await app.Window.Clipboard!.SetTextAsync("");
        app.Tap("PasteButton");
        var editor = app.Get<TextBox>("PasteInput");
        await app.Window.Clipboard!.SetTextAsync(new string('x', 1023) + "🌊 " + new string('y', 4000) + ". All here.");
        editor.Paste();
        await app.UntilAsync(() => app.Visible("PastePages"));
        Assert.False(char.IsHighSurrogate(editor.Text![^1]));
        app.Tap("StartButton");
        app.Tap("NextButton");
        Assert.Equal("All here.", app.Sentence);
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
    public void AdaptiveSpeedIsLabeledAsAnAverageAndThe750WpmLimitPersists()
    {
        var store = new MemorySettings();
        using (var app = new ReaderWindow(store, width: 320, mobileLayout: true))
        {
            Assert.Equal("200 WPM average", app.Get<TextBlock>("HeaderSpeedText").Text);
            app.Tap("SettingsButton");
            Assert.Equal("WPM average", app.Get<TextBlock>("SpeedUnit").Text);
            app.Tap("TimingSwitch");
            Assert.Equal("WPM", app.Get<TextBlock>("SpeedUnit").Text);
            app.Tap("TimingSwitch");
            var slider = app.Get<Slider>("SpeedSlider");
            Assert.Equal(750, slider.Maximum);
            Assert.True(slider.Focus());
            app.Window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
            app.Window.KeyReleaseQwerty(PhysicalKey.End, RawInputModifiers.None);
            app.Window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            app.Window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.Equal(725, slider.Value);
            app.Tap("SaveButton");
            app.Tap("SampleButton");
            app.Tap("Faster");
            Assert.Equal("750", app.Get<TextBlock>("ValueText").Text);
            Assert.Equal("WPM average", app.Get<TextBlock>("SpeedUnit").Text);
            Assert.False(app.Get<Button>("Faster").IsEnabled);
        }
        using var next = new ReaderWindow(store, width: 320, mobileLayout: true);
        Assert.Equal("750 WPM average", next.Get<TextBlock>("HeaderSpeedText").Text);
        next.Tap("SettingsButton");
        next.Tap("TimingSwitch");
        next.Tap("SaveButton");
        Assert.Equal("750 WPM", next.Get<TextBlock>("HeaderSpeedText").Text);
        next.Tap("SampleButton");
        Assert.Equal("WPM", next.Get<TextBlock>("SpeedUnit").Text);
    }

    [AvaloniaFact]
    public void DraggingTheSpeedSliderPreviewsTicksAndSavesOnlyTheFinalValue()
    {
        var store = new MemorySettings();
        using var app = new ReaderWindow(store, mobileLayout: true);
        app.Tap("SampleButton");
        var center = app.Center("SpeedSlider");
        var slider = app.Get<Slider>("SpeedSlider");
        var original = store.Writes;
        using var finger = app.Window.TouchBegin(center);
        Assert.Equal(0, slider.Value % 25);
        Assert.InRange(slider.Value, 400, 425);
        var end = center.WithX(center.X - slider.Bounds.Width / 2);
        app.Window.TouchMove(finger, end);
        Assert.Equal("75", app.Get<TextBlock>("ValueText").Text);
        Assert.Equal(original, store.Writes);
        app.Window.TouchEnd(finger, end);
        Assert.Equal(original + 1, store.Writes);
        Assert.Equal(75, store.Load().WordsPerMinute);
        Assert.False(app.Get<Button>("Slower").IsEnabled);
        app.Tap("Faster");
        Assert.Equal(100, store.Load().WordsPerMinute);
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
        Assert.Equal(225, reopened.Get<Slider>("SpeedSlider").Value);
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
        settings.Save(Classic with { WordScale = 150, LandscapeControls = ControlSide.Left });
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
        Assert.InRange(Math.Abs(large.Center.X - target.X), 0, 2);

        // A capital is taller than the 'e' in Somewhere. Their feet share a baseline
        // apart from the slight overshoot of the curved e, even at maximum zoom.
        app.Tap("NextButton");
        Assert.Equal("A", app.Word);
        var capital = app.FocusInk();
        Assert.InRange(Math.Abs(capital.Center.X - target.X), 0, 2);
        Assert.InRange(Math.Abs(capital.Bottom - large.Bottom), 0, 3);
        app.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Equal(capital, app.FocusInk());
        app.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Tap("PreviousButton");
        Assert.Equal(large, app.FocusInk());
    }

    [AvaloniaTheory]
    [InlineData(2.625)]
    [InlineData(3)]
    public void PhoneZoomKeepsTheSamePhysicalBaselineAtEveryStep(double density)
    {
        using var app = new ReaderWindow(mobileLayout: true);
        app.Window.SetRenderScaling(density);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Load(new("x\n\nxxxxxxxxxxxxxxxxxxxxxxxx", "Test"));
        var baseline = app.FocusInk().Bottom;
        for (var zoom = ReaderSettings.MinScale; zoom <= ReaderSettings.MaxScale; zoom += 10)
        {
            reader.ApplySettings(Classic with { WordScale = zoom });
            var normal = app.FocusInk();
            Assert.Equal(baseline, normal.Bottom);
            reader.Jump(true);
            var fitted = app.FocusInk();
            Assert.True(fitted.Height < normal.Height);
            Assert.Equal(baseline, fitted.Bottom);
            reader.Jump(false);
        }
    }

    [AvaloniaTheory]
    [InlineData(390, 844, true)]
    [InlineData(1200, 860, false)]
    public void PreviewGrowsWithoutMovingTheBaselineOrTheSlider(int width, int height, bool mobile)
    {
        using var app = new ReaderWindow(width: width, height: height, mobileLayout: mobile);
        app.Tap("SettingsButton");
        app.Tap("AppearanceButton");
        var preview = app.Get<FocusWord>("Preview");
        var slider = app.Get<Slider>("WordSize");
        var center = app.Center("WordSize");
        var original = app.FocusInk("Preview");
        var box = preview.Bounds;
        slider.Value = slider.Maximum;
        var enlarged = app.FocusInk("Preview");
        Assert.True(preview.Bounds.Height > box.Height);
        Assert.InRange(Math.Abs(enlarged.Height - original.Height * slider.Maximum / 100), 0, 2);
        Assert.InRange(Math.Abs(enlarged.Bottom - original.Bottom), 0, 1);
        Assert.Equal(center, app.Center("WordSize"));
    }

    [AvaloniaTheory]
    [InlineData(390, 844, true, ReaderFont.Inter, 150)]
    [InlineData(390, 844, true, ReaderFont.OpenDyslexic, 150)]
    [InlineData(812, 375, true, ReaderFont.Lexend, 150)]
    [InlineData(1024, 768, true, ReaderFont.Inter, 150)]
    [InlineData(1200, 860, false, ReaderFont.Inter, 150)]
    [InlineData(1920, 1080, false, ReaderFont.Inter, 300)]
    public async Task ZoomExpandsTheGuidesAroundOneScreenBaseline(int width, int height, bool mobile, ReaderFont font, int zoom)
    {
        var settings = new MemorySettings();
        settings.Save(Classic with { Font = font, WideSpacing = font == ReaderFont.OpenDyslexic });
        using var app = new ReaderWindow(settings, width, height, mobileLayout: mobile);
        // Each paragraph focuses a flat-bottomed x. Tall accents and descenders fit
        // in the available space; only the final paragraph needs to shrink.
        var medium = width >= 1000 ? "xxxxxxxxxxxx" : "xxxx";
        await app.Window.Clipboard!.SetTextAsync($"x\n\nÁxx\n\ngxg\n\n{medium}\n\n{new string('x', 24)}");
        app.Tap("PasteButton");
        app.Tap("StartButton");
        var word = app.Get<FocusWord>("CurrentWord");
        var normal = app.FocusInk();
        var originalBox = word.Bounds;
        var play = app.Center("PlayButton");
        app.Tap("SettingsButton");
        app.Tap("AppearanceButton");
        app.Get<Slider>("WordSize").Value = zoom;
        app.Tap("SaveButton");
        var large = app.FocusInk();
        var box = word.Bounds;
        Assert.True(box.Height > originalBox.Height, $"Guide height stayed at {originalBox.Height} at {zoom}%");
        Assert.True(box.Width > originalBox.Width);
        Assert.InRange(Math.Abs(large.Height - normal.Height * zoom / 100), 0, 2);
        Assert.Equal(normal.Bottom, large.Bottom);
        Assert.Equal(play, app.Center("PlayButton"));

        foreach (var text in new[] { "Áxx", "gxg", medium })
        {
            app.Tap("NextButton");
            var next = app.FocusInk();
            Assert.Equal(text, app.Word);
            Assert.Equal(box, word.Bounds);
            Assert.InRange(Math.Abs(next.Height - large.Height), 0, 1);
            Assert.Equal(normal.Bottom, next.Bottom);
        }
        app.Tap("NextButton");
        var fitted = app.FocusInk();
        Assert.True(fitted.Height < large.Height);
        Assert.Equal(normal.Bottom, fitted.Bottom);
        Assert.Equal(box, word.Bounds);
        using var finger = app.Window.TouchBegin(play);
        Assert.Equal(fitted, app.FocusInk());
        app.Window.TouchEnd(finger, play);
        app.Tap("PreviousButton");
        Assert.Equal(large, app.FocusInk());
    }

    [AvaloniaTheory]
    [InlineData(320, 400, ReaderFont.Inter)]
    [InlineData(1200, 515, ReaderFont.Inter)]
    [InlineData(900, 600, ReaderFont.OpenDyslexic)]
    public void ShortWindowsKeepTheBaselineAndRoomForThePausedLine(int width, int height, ReaderFont font)
    {
        var settings = Classic with { Font = font, WideSpacing = font == ReaderFont.OpenDyslexic };
        using var app = new ReaderWindow(width: width, height: height);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.ApplySettings(settings);
        reader.Load(new("x\n\nÁxx\n\ngxx with context", "Test"));
        var original = app.FocusInk();
        reader.ApplySettings(settings with { WordScale = 300 });
        var enlarged = app.FocusInk();
        Assert.True(enlarged.Height > original.Height);
        Assert.Equal(original.Bottom, enlarged.Bottom);
        app.Tap("NextButton");
        var tall = app.FocusInk();
        Assert.True(tall.Height < enlarged.Height); // The capital's accent really does run out of headroom.
        Assert.Equal(original.Bottom, tall.Bottom);
        app.Tap("NextButton");
        Assert.Equal(enlarged, app.FocusInk());
        var word = app.Get<FocusWord>("CurrentWord");
        var context = app.Get<ScrollViewer>("ContextArea");
        var line = app.Get<TextBlock>("ContextText").TextLayout.TextLines[0];
        Assert.True(context.Bounds.Height >= line.Height - 1);
        Assert.True(line.Baseline < context.Bounds.Height);
        Assert.True(word.Bounds.Bottom < context.Bounds.Top);
        var controls = app.Get<Control>("ControlsPanel");
        Assert.True(context.TranslatePoint(new(0, context.Bounds.Height), controls)!.Value.Y <= 0);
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
            store.Save(Classic with { LandscapeControls = side, Font = ReaderFont.OpenDyslexic, WideSpacing = true });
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
    public void ContextFollowsReflowSourceChangesAndReplacementAtTheSameIndex()
    {
        using var app = new ReaderWindow();
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Load(new("An ordinary\nsoft wrap.\n```\n  return answer;\n```\nNow back to prose.", "notes"));
        Assert.Equal("An ordinary soft wrap.", app.Sentence);
        app.Tap("NextButton");
        Assert.Equal("  return answer;", app.Sentence);
        app.Tap("NextButton");
        Assert.Equal("Now back to prose.", app.Sentence);
        reader.ApplySettings(Classic with { WideSpacing = true });
        Assert.Equal("Now back to prose.", app.Sentence);
        app.Tap("PreviousButton");
        Assert.Equal("  return answer;", app.Sentence);
        reader.ApplySettings(Classic);
        app.Tap("PreviousButton");
        reader.Load(new("A replacement.", "next"));
        Assert.Equal("A replacement.", app.Sentence);
        Assert.Equal("1 / 2", app.Get<TextBlock>("ProgressText").Text);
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
        public string? Path { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Path = request.RequestUri?.AbsolutePath;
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
        app.Get<ScrollViewer>("SettingsScroll").ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        app.Tap("MotionSwitch");
        app.Tap("SaveButton");
        Assert.Null(sensor.Report);
        using var hold = app.Window.TouchBegin(play);
        Assert.NotNull(sensor.Report);
        var ink = app.FocusInk();
        Assert.Empty(CuePixels(app));
        sensor.Report(new(new(0, 0, 1), new(-3, 2, 0), 90));
        Assert.NotEmpty(CuePixels(app));
        Assert.Equal(ink, app.FocusInk());
        app.Window.TouchEnd(hold, play);
        Assert.Null(sensor.Report);
        Assert.Empty(CuePixels(app));
    }

    [AvaloniaTheory]
    [InlineData(390, 844, false)]
    [InlineData(812, 375, true)]
    public void ColoredCuesHoldTheirPositionsAcrossPausesAndStayOutsideTheZoomedGuides(int width, int height, bool dark)
    {
        var store = new MemorySettings();
        store.Save(Classic with { MotionCues = true, WordScale = 150, DarkTheme = dark });
        var sensor = new TestSensor();
        using var app = new ReaderWindow(store, width, height, sensor, mobileLayout: true);
        app.Tap("SampleButton");
        var word = app.Get<FocusWord>("CurrentWord");
        var stage = app.Get<MotionDots>("Dots");
        var top = word.TranslatePoint(default, stage)!.Value.Y;
        var play = app.Center("PlayButton");
        using var finger = app.Window.TouchBegin(play);
        sensor.Report!(default);
        var resting = CuePixels(app);
        Assert.Equal(4, resting.Select(p => p.Color).Distinct().Count());
        Assert.Contains(resting, p => p.X < 50 && p.Y < top);
        Assert.Contains(resting, p => p.X > stage.Bounds.Width - 50 && p.Y > top + word.Bounds.Height);
        Assert.All(resting, p =>
        {
            Assert.True(p.Y < top || p.Y > top + word.Bounds.Height);
            Assert.True(p.X < 50 || p.X > stage.Bounds.Width - 50);
        });
        app.Window.TouchEnd(finger, play);
        app.Tap("NextButton");
        using var resume = app.Window.TouchBegin(play);
        sensor.Report!(default);
        Assert.Equal(resting, CuePixels(app));
        app.Window.TouchEnd(resume, play);
        using var moving = app.Window.TouchBegin(play);
        sensor.Report!(new(default, new(4, 0, 0), 0));
        var shifted = CuePixels(app);
        Assert.True(shifted.Min(p => p.X) < resting.Min(p => p.X));
        Assert.True(shifted.Max(p => p.X) < resting.Max(p => p.X));
        app.Window.TouchEnd(moving, play);
    }

    // Inspect the solid centers actually painted by Skia in the reading column.
    private static List<(int X, int Y, Color Color)> CuePixels(ReaderWindow app)
    {
        using var frame = app.Window.CaptureRenderedFrame()!;
        using var data = frame.Lock();
        var stage = app.Get<MotionDots>("Dots");
        var origin = stage.TranslatePoint(default, app.Window)!.Value;
        var colors = app.Get<FocusWord>("CurrentWord").Typography.Colors.Dots.Cast<ISolidColorBrush>().Select(b => b.Color).ToArray();
        var red = data.Format == PixelFormat.Rgba8888 ? 0 : 2;
        var row = new byte[(int)stage.Bounds.Width * 4];
        var pixels = new List<(int, int, Color)>();
        for (var y = 0; y < (int)stage.Bounds.Height; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(data.Address + data.RowBytes * ((int)origin.Y + y) + (int)origin.X * 4,
                row, 0, row.Length);
            for (var i = 0; i < row.Length; i += 4)
            {
                var color = Color.FromRgb(row[i + red], row[i + 1], row[i + 2 - red]);
                if (colors.Contains(color)) pixels.Add((i / 4, y, color));
            }
        }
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
        public MemorySettings(bool useDefaults = false)
        {
            if (!useDefaults) Save(Classic);
        }
        public int Writes { get; private set; }
        protected override string? Read() => _json;
        protected override void Write(string json)
        {
            Writes++;
            _json = json;
        }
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

        public Rect FocusInk(string name = "CurrentWord")
        {
            using var frame = Window.CaptureRenderedFrame()!;
            var word = Get<FocusWord>(name);
            var area = new Rect(word.TranslatePoint(default, Window)!.Value, word.Bounds.Size);
            return FocusWordRenderingTests.AccentBounds(frame, area, Window.RenderScaling);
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

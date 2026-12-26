using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Pace.Core;
using Pace.Views;

namespace Pace.Tests;

public sealed partial class ReaderEndToEndTests
{
    private static Point PageWord(ReaderWindow app, int index)
    {
        var page = app.Get<PassageView>("Passage");
        var bounds = page.WordBounds(index);
        Assert.NotNull(bounds);
        Assert.Equal(index, page.HitWord(bounds.Value.Center));
        return page.TranslatePoint(bounds.Value.Center, app.Window)!.Value;
    }

    [AvaloniaFact]
    public async Task HoldAnArbitraryWordAndReleaseToTheSameLineAtTheNewPosition()
    {
        var store = new MemorySettings(useDefaults: true);
        using var app = new ReaderWindow(store, mobileLayout: true);
        Assert.Equal("Base pace", app.Get<TextBlock>("HeaderSpeedText").Text);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Load(new("First line.\n\nThis little stone belongs to the river.\n\nOne last line.", "notes"));
        Dispatcher.UIThread.RunJobs();
        Assert.False(app.Visible("CurrentWord"));
        Assert.False(app.Visible("ValueText"));
        Assert.False(app.Visible("SpeedUnit"));
        var stone = PageWord(app, 4);
        var play = app.Center("PlayButton");
        using var finger = app.Window.TouchBegin(stone);
        await app.UntilAsync(() => app.Visible("CurrentWord"));
        Assert.Equal("stone", app.Word);
        Assert.False(app.Get<Grid>("Page").IsHitTestVisible);
        Assert.Equal(play, app.Center("PlayButton"));
        await app.UntilAsync(() => app.Word == "belongs");
        app.Window.TouchEnd(finger, new(12, 100));
        Assert.False(app.Visible("CurrentWord"));
        Assert.True(app.Get<Grid>("Page").IsHitTestVisible);
        Assert.Equal("6 / 12", app.Get<TextBlock>("ProgressText").Text);
        Assert.Equal(stone, PageWord(app, 4));
        app.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Equal("belongs", app.Word);
        app.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Equal(play, app.Center("PlayButton"));
        app.Tap("PreviousButton");
        Assert.Equal("3 / 12", app.Get<TextBlock>("ProgressText").Text);
        app.Tap("NextButton");
        Assert.Equal("10 / 12", app.Get<TextBlock>("ProgressText").Text);
    }

    [AvaloniaFact]
    public async Task ScrollingOrReplacingTheDocumentCancelsAnUncommittedHold()
    {
        using var app = new ReaderWindow(new MemorySettings(useDefaults: true), mobileLayout: true);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Load(new(string.Concat(Enumerable.Repeat("Sunlight broke through the clouds.\n\n", 100)), "book"));
        Dispatcher.UIThread.RunJobs();
        var start = PageWord(app, 15);
        using var finger = app.Window.TouchBegin(start);
        app.Window.TouchMove(finger, start - new Vector(0, 20));
        app.Window.TouchMove(finger, start - new Vector(0, 140));
        await Task.Delay(315, TestContext.Current.CancellationToken);
        Assert.False(app.Visible("CurrentWord"));
        app.Window.TouchEnd(finger, start - new Vector(0, 140));
        Assert.Equal("1 / 500", app.Get<TextBlock>("ProgressText").Text);
        Assert.False(app.Visible("DefinitionCard"));
        Assert.True(app.Get<PassageView>("Passage").Offset.Y > 0);

        reader.Load(new("Now try replacing me.", "old"));
        Dispatcher.UIThread.RunJobs();
        var first = PageWord(app, 1);
        using var second = app.Window.TouchBegin(first);
        reader.Load(new("Replacement starts here.", "new"));
        await Task.Delay(315, TestContext.Current.CancellationToken);
        app.Window.TouchEnd(second, first);
        Assert.False(app.Visible("CurrentWord"));
        Assert.Equal("1 / 3", app.Get<TextBlock>("ProgressText").Text);
    }

    [AvaloniaFact]
    public void SavingASettingWhileBrowsingDoesNotJumpBackToThePlaybackPosition()
    {
        var store = new MemorySettings(useDefaults: true);
        using var app = new ReaderWindow(store, mobileLayout: true);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Load(new(string.Concat(Enumerable.Repeat("The last ferry is leaving.\n\n", 250)), "travel"));
        Dispatcher.UIThread.RunJobs();
        var passage = app.Get<PassageView>("Passage");
        passage.ScrollToEnd();
        var lastWord = PageWord(app, 1249);
        app.Tap("SettingsButton");
        app.Tap("AnalogSwitch");
        app.Tap("SaveButton");
        Assert.Equal(lastWord, PageWord(app, 1249));
        Assert.Null(passage.WordBounds(0));
    }

    [AvaloniaFact]
    public async Task LiveDragChangesDirectionWithoutChangingTheStoredSliderOrSkippingAWord()
    {
        var store = new MemorySettings(useDefaults: true);
        using var app = new ReaderWindow(store, mobileLayout: true);
        app.Tap("SampleButton");
        app.Tap("NextButton");
        var writes = store.Writes;
        var play = app.Center("PlayButton");
        using var touch = app.Window.TouchBegin(play);
        Assert.Equal("A", app.Word);
        var label = app.Get<TextBlock>("PaceLabel");
        void Move(int x) => app.Window.TouchMove(touch, play.WithX(play.X + x));
        Move(50);
        Assert.Equal("Faster", label.Text);
        Move(-35);
        Assert.Equal("Slower", label.Text);
        Move(-125);
        Assert.Equal("Rewinding", label.Text);
        await app.UntilAsync(() => app.Word == "trees.");
        Move(0);
        Assert.Equal("Base pace", label.Text);
        await app.UntilAsync(() => app.Word == "A");
        Move(65);
        app.Window.TouchEnd(touch, play.WithX(play.X + 65));
        Assert.Equal("Base pace", label.Text);
        Assert.Equal(200, app.Get<Slider>("SpeedSlider").Value);
        Assert.Equal(writes, store.Writes);
        Assert.False(app.Visible("CurrentWord"));
        Assert.Equal("12 / 78", app.Get<TextBlock>("ProgressText").Text);
    }

    [AvaloniaFact]
    public async Task PageTapUsesTheTouchedSentenceAndAHoldCancelsItsLookup()
    {
        var store = new MemorySettings(useDefaults: true);
        using var app = new ReaderWindow(store, mobileLayout: true);
        var responses = new DelayedRequest();
        using var http = new HttpClient(responses);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Dictionary = new(http);
        reader.Load(new("This is a sentence.\n\nDie alte Schule liegt in der Nähe des Hauses.", "notes"));
        Dispatcher.UIThread.RunJobs();
        var point = PageWord(app, 6);
        using var tap = app.Window.TouchBegin(point);
        app.Window.TouchEnd(tap, point);
        await app.UntilAsync(() => app.Visible("DefinitionLoading"));
        Assert.Equal("/api/v1/entries/de/Schule", responses.Path);
        Assert.Equal("1 / 13", app.Get<TextBlock>("ProgressText").Text);

        app.Window.MouseDown(point, MouseButton.Left);
        await app.UntilAsync(() => app.Visible("CurrentWord"));
        Assert.True(responses.Cancelled);
        Assert.Equal("Schule", app.Word);
        Assert.Equal(1, responses.Calls);
        responses.Complete();
        var faster = point.WithX(point.X + 55);
        app.Window.MouseMove(faster, RawInputModifiers.LeftMouseButton);
        Assert.Equal("Faster", app.Get<TextBlock>("PaceLabel").Text);
        app.Window.MouseUp(faster, MouseButton.Left);
        Assert.False(app.Visible("CurrentWord"));
        Assert.False(app.Visible("DefinitionCard"));
        Assert.Equal("Base pace", app.Get<TextBlock>("PaceLabel").Text);
    }

    [AvaloniaFact]
    public void ToggleModeKeepsPlayingAfterADragButAWordHoldStillReturnsToThePage()
    {
        var store = new MemorySettings(useDefaults: true);
        store.Save(new(HoldToRead: false));
        using var app = new ReaderWindow(store, mobileLayout: true);
        app.Tap("SampleButton");
        var point = PageWord(app, 2);
        using var word = app.Window.TouchBegin(point);
        app.Window.TouchMove(word, point.WithX(point.X + 48));
        Assert.Equal("the", app.Word);
        Assert.Equal("Faster", app.Get<TextBlock>("PaceLabel").Text);
        app.Window.TouchEnd(word, point.WithX(point.X + 48));
        Assert.False(app.Visible("CurrentWord"));
        app.Tap("PlayButton");
        Assert.Equal("the", app.Word);
        var play = app.Center("PlayButton");
        using var finger = app.Window.TouchBegin(play);
        app.Window.TouchMove(finger, play.WithX(play.X - 46));
        Assert.Equal("Slower", app.Get<TextBlock>("PaceLabel").Text);
        app.Window.TouchEnd(finger, play.WithX(play.X - 46));
        Assert.Equal("Base pace", app.Get<TextBlock>("PaceLabel").Text);
        Assert.True(app.Visible("CurrentWord"));
        app.Tap("PlayButton");
        Assert.False(app.Visible("CurrentWord"));
        Assert.Equal(new ReaderSettings(HoldToRead: false), store.Load());
    }

    [AvaloniaFact]
    public async Task EndingAndDeactivationClearTemporaryPaceAndTheNextHoldCanStartAnywhere()
    {
        var store = new MemorySettings(useDefaults: true);
        using var app = new ReaderWindow(store);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Load(new("Left right.", "end"));
        Dispatcher.UIThread.RunJobs();
        var last = PageWord(app, 1);
        using var contact = app.Window.TouchBegin(last);
        app.Window.TouchMove(contact, last.WithX(last.X + 100));
        Assert.Equal("right.", app.Word);
        await app.UntilAsync(() => !app.Visible("CurrentWord"));
        Assert.Equal("Hold to replay", app.Get<TextBlock>("PlayLabel").Text);
        Assert.Equal("Base pace", app.Get<TextBlock>("PaceLabel").Text);
        app.Window.TouchEnd(contact, last);
        using var again = app.Window.TouchBegin(last);
        await app.UntilAsync(() => app.Visible("CurrentWord"));
        Assert.Equal("right.", app.Word);
        app.Window.TouchMove(again, last.WithX(10));
        Assert.Equal("Rewinding", app.Get<TextBlock>("PaceLabel").Text);
        app.View.Pause();
        app.Window.TouchEnd(again, last);
        Assert.Equal("Base pace", app.Get<TextBlock>("PaceLabel").Text);
        Assert.False(app.Visible("CurrentWord"));
        Assert.Equal("2 / 2", app.Get<TextBlock>("ProgressText").Text);
    }

    [AvaloniaFact]
    public void BothExperimentsCanBeDisabledSeparatelyAtTheCurrentPositionAndSurviveRestart()
    {
        var store = new MemorySettings(useDefaults: true);
        using (var app = new ReaderWindow(store))
        {
            app.Tap("SampleButton");
            app.Tap("NextButton");
            app.Tap("SettingsButton");
            app.Tap("AnalogSwitch");
            Assert.Equal("200", app.Get<TextBlock>("ValueText").Text);
            app.Tap("SaveButton");
            Assert.False(app.Visible("CurrentWord"));
            Assert.True(app.Visible("Passage"));
            Assert.Equal("WPM average", app.Get<TextBlock>("SpeedUnit").Text);
            app.Tap("SettingsButton");
            app.Tap("SeamlessSwitch");
            app.Tap("SaveButton");
            Assert.Equal("A", app.Word);
            Assert.False(app.Visible("Passage"));
            Assert.StartsWith("A little way", app.Sentence);
            var play = app.Center("PlayButton");
            using var finger = app.Window.TouchBegin(play);
            app.Window.TouchMove(finger, play.WithX(10));
            Assert.False(app.Visible("AnalogReadout"));
            app.Window.TouchEnd(finger, play.WithX(10));
        }
        using var next = new ReaderWindow(store);
        Assert.Equal("200 WPM average", next.Get<TextBlock>("HeaderSpeedText").Text);
        next.Tap("SampleButton");
        Assert.Equal("Somewhere", next.Word);
        next.Tap("SettingsButton");
        next.Tap("SeamlessSwitch");
        next.Tap("AnalogSwitch");
        next.Tap("CloseButton");
        Assert.Equal(Classic, store.Load());
        Assert.Equal("Somewhere", next.Word);
    }
}

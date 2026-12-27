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
    [AvaloniaFact]
    public async Task OptInExpandsOnlyDuringPlaybackAndFinishesOnTheLastWord()
    {
        var store = new MemorySettings();
        using var app = new ReaderWindow(store);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Load(new("New York.", "city"));
        reader.SpaceDown();
        Assert.Equal("New", app.Word);
        reader.SpaceUp();
        app.Tap("SettingsButton");
        app.Tap("ShortPhrasesSwitch");
        app.Tap("SaveButton");
        Assert.True(store.Load().ShortPhrases);
        Assert.Equal("New", app.Word);
        reader.SpaceDown();
        Assert.Equal("New York.", app.Word);
        Assert.False(app.Visible("ContextText"));
        reader.SpaceUp();
        Assert.Equal("New", app.Word);
        Assert.Equal("New York.", app.Sentence);
        reader.SpaceDown();
        await app.UntilAsync(() => app.Visible("ContextText"));
        Assert.Equal("York.", app.Word);
        Assert.Equal("2 / 2", app.Get<TextBlock>("ProgressText").Text);
        reader.SpaceUp();
        app.Tap("SettingsButton");
        app.Tap("ShortPhrasesSwitch");
        app.Tap("SaveButton");
        reader.SpaceDown();
        Assert.Equal("New", app.Word);
        reader.SpaceUp();
    }

    [AvaloniaTheory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task TappingTheLastWordOfAFittedPhrasePausesThereAndLooksUpOnlyThatWord(bool seamless, bool definitions)
    {
        var store = new MemorySettings();
        store.Save(new(ShortPhrases: true, SeamlessReading: seamless, HoldToRead: false, Definitions: definitions,
            WideSpacing: true, WordScale: 150));
        using var app = new ReaderWindow(store, width: 320, mobileLayout: true);
        var requests = new DelayedRequest();
        using var http = new HttpClient(requests);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Dictionary = new(http);
        const string sentence = "New York City is in the United States.";
        reader.Load(new("First sentence. " + sentence, "city"));
        app.Tap("NextButton");
        app.Tap("PlayButton");
        Assert.Equal("New York City", app.Word);
        var focus = app.Get<FocusWord>("CurrentWord");
        var bounds = focus.WordBounds;
        var point = focus.TranslatePoint(new(bounds.Right - 0.1 * bounds.Width, bounds.Center.Y), app.Window)!.Value;
        using var tap = app.Window.TouchBegin(point);
        app.Window.TouchEnd(tap, point);
        if (definitions)
        {
            await app.UntilAsync(() => app.Visible("DefinitionLoading"));
            Assert.EndsWith("/city", requests.Path, StringComparison.OrdinalIgnoreCase);
            app.Tap("CloseDefinitionButton");
            requests.Complete();
        }
        Assert.Equal("5 / 10", app.Get<TextBlock>("ProgressText").Text);
        if (seamless) Assert.True(app.Visible("Passage"));
        else
        {
            Assert.Equal("City", app.Word);
            Assert.Equal(sentence, app.Sentence);
        }
        app.Tap("PlayButton");
        Assert.Equal("City", app.Word);
        Assert.Equal(definitions ? 1 : 0, requests.Calls);
    }

    [AvaloniaFact]
    public void WrappedNamesUseOneDisplayLineAndKeepTheOriginalWordOffsets()
    {
        var store = new MemorySettings();
        store.Save(Classic with { ShortPhrases = true, Definitions = false, HoldToRead = false });
        using var app = new ReaderWindow(store, mobileLayout: true);
        app.Tap("SampleButton");
        var reader = app.Get<ReaderView>("Reader");
        reader.Load(new("New\nYork is a city. New York is busy.", "text"));
        app.Tap("PlayButton");
        Assert.Equal("New York", app.Word);
        var focus = app.Get<FocusWord>("CurrentWord");
        var bounds = focus.WordBounds;
        var point = focus.TranslatePoint(new(bounds.Right - bounds.Width * 0.15, bounds.Center.Y), app.Window)!.Value;
        using var contact = app.Window.TouchBegin(point);
        app.Window.TouchEnd(contact, point);
        Assert.Equal("York", app.Word);
        Assert.Equal("New York is a city.", app.Sentence);
    }

    [AvaloniaFact]
    public async Task PageHoldCanStartInsideAPhraseAndRewindOneWordBeforeResuming()
    {
        var store = new MemorySettings();
        store.Save(new(ShortPhrases: true));
        using var app = new ReaderWindow(store, mobileLayout: true);
        app.Tap("SampleButton");
        app.Get<ReaderView>("Reader").Load(new("First. New York City. Last.", "city"));
        Dispatcher.UIThread.RunJobs();
        var york = PageWord(app, 2);
        using var hold = app.Window.TouchBegin(york);
        await app.UntilAsync(() => app.Visible("CurrentWord"));
        Assert.Equal("York City.", app.Word);
        var reverse = york.WithX(5);
        app.Window.TouchMove(hold, reverse);
        Assert.Equal("Rewinding", app.Get<TextBlock>("PaceLabel").Text);
        Assert.Equal("York", app.Word);
        await app.UntilAsync(() => app.Word == "New");
        app.Window.TouchEnd(hold, reverse);
        Assert.Equal("2 / 5", app.Get<TextBlock>("ProgressText").Text);
        Assert.Equal(york, PageWord(app, 2));
        app.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Equal("New York City.", app.Word);
        app.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Tap("NextButton");
        Assert.Equal("5 / 5", app.Get<TextBlock>("ProgressText").Text);
    }
}

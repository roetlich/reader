using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BenchmarkDotNet.Attributes;
using Pace;
using Pace.Core;
using Pace.Views;

[MemoryDiagnoser]
public class InteractionBenchmarks
{
    private Window _window = null!;
    private Point _next, _previous, _play, _faster, _slower, _settings, _close;

    [GlobalSetup]
    public void Setup()
    {
        AppBuilder.Configure<App>().WithInterFont().UseSkia()
            .UseHeadless(new() { UseHeadlessDrawing = false, ShouldRenderOnUIThread = true })
            .SetupWithoutStarting();
        _window = new() { Width = 390, Height = 844, Content = new MainView(new MemorySettings(), mobileLayout: true) };
        _window.Show();
        Dispatcher.UIThread.RunJobs();

        Tap(PrepareButton("SampleButton"));
        _next = PrepareButton("NextButton");
        _previous = PrepareButton("PreviousButton");
        _play = PrepareButton("PlayButton");
        _faster = PrepareButton("Faster");
        _slower = PrepareButton("Slower");
        _settings = PrepareButton("SettingsButton");
        Tap(_settings);
        _close = PrepareButton("CloseButton");
        Tap(_close);
    }

    // Report per tap. Opposite taps restore the starting state on every invocation.
    [Benchmark(OperationsPerInvoke = 2)]
    public void JumpSentence()
    {
        Tap(_next);
        Tap(_previous);
    }

    // Draw the playing state, then release before the first dwell expires.
    [Benchmark] public void HoldAndRelease() => Tap(_play);

    [Benchmark(OperationsPerInvoke = 2)]
    public void ChangeSpeed()
    {
        Tap(_faster);
        Tap(_slower);
    }

    [Benchmark(OperationsPerInvoke = 2)]
    public void ToggleSettings()
    {
        Tap(_settings);
        Tap(_close);
    }

    // Avalonia.Headless pumps dispatcher jobs, layout and Skia rendering on each touch edge.
    private void Tap(Point point)
    {
        using var touch = _window.TouchBegin(point);
        _window.TouchEnd(touch, point);
    }

    private Point PrepareButton(string name)
    {
        var button = _window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Name == name && b.IsEffectivelyVisible);
        // Draw both button states without driving Fluent's 75 ms press animation to completion.
        button.Transitions = null;
        return button.TranslatePoint(new Rect(button.Bounds.Size).Center, _window)!.Value;
    }

    [GlobalCleanup]
    public void Cleanup() => _window.Close();

    private sealed class MemorySettings : SettingsStore
    {
        private string? _json;
        protected override string? Read() => _json;
        protected override void Write(string json) => _json = json;
    }
}

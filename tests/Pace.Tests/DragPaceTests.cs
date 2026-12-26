using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Pace.Core;
using Pace.Views;

namespace Pace.Tests;

public sealed class DragPaceTests
{
    [Theory]
    [Trait("Category", "unit")]
    [InlineData(48)]
    [InlineData(105)]
    [InlineData(160)]
    public void AShortThrowAllowsTheSameFineAdjustmentsAsALongOne(double reach)
    {
        DragPace Move(double fraction) => DragPace.FromDrag(200, fraction * reach, reach);

        var rest = new DragPace(200, false);
        Assert.Equal(rest, Move(-0.05));
        Assert.Equal(rest, Move(0));
        Assert.Equal(rest, Move(0.05));
        Assert.Equal(new DragPace(187, false), Move(-0.2));
        Assert.Equal(new DragPace(212, false), Move(0.2));
        Assert.Equal(new DragPace(112, false), Move(-0.5));
        Assert.Equal(new DragPace(321, false), Move(0.5));
        Assert.Equal(new DragPace(750, false), Move(1));
    }

    [Theory]
    [Trait("Category", "unit")]
    [InlineData(75)]
    [InlineData(200)]
    [InlineData(750)]
    public void OnlyTheLastQuarterRewindsAndEvenFullRewindIsWordByWord(int speed)
    {
        Assert.Equal(new DragPace(75, false), DragPace.FromDrag(speed, -120, 160));
        Assert.Equal(new DragPace(75, true), DragPace.FromDrag(speed, -121, 160));
        Assert.Equal(new DragPace(156, true), DragPace.FromDrag(speed, -144, 160));
        Assert.Equal(new DragPace(200, true), DragPace.FromDrag(speed, -160, 160));
        Assert.Equal(new DragPace(200, true), DragPace.FromDrag(speed, -320, 160));

        var previous = int.MinValue;
        for (var delta = -180; delta <= 180; delta++)
        {
            var pace = DragPace.FromDrag(speed, delta, 160);
            Assert.InRange(pace.WordsPerMinute, 75, 750);
            var signed = pace.Reverse ? -pace.WordsPerMinute : pace.WordsPerMinute;
            Assert.True(signed >= previous);
            previous = signed;
        }
    }

    [Fact]
    [Trait("Category", "unit")]
    public void MissingTravelKeepsTheClampedBase()
    {
        Assert.Equal(new DragPace(75, false), DragPace.FromDrag(int.MinValue, 0, 105));
        Assert.Equal(new DragPace(750, false), DragPace.FromDrag(int.MaxValue, 0, 105));
        Assert.Equal(new DragPace(200, false), DragPace.FromDrag(200, -10, 0));
    }

    [AvaloniaFact]
    [Trait("Category", "integration")]
    public void TemporaryFeedbackFitsLandscapeWithoutChangingTheBaseOrMovingTheSlider()
    {
        var control = new SpeedControl { Speed = 200 };
        var window = new Window { Width = 216, Height = 90, Content = control };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var slider = control.FindControl<Slider>("SpeedSlider")!;
            var value = control.FindControl<TextBlock>("ValueText")!;
            var unit = control.FindControl<TextBlock>("SpeedUnit")!;
            var label = control.FindControl<TextBlock>("PaceLabel")!;
            var height = control.DesiredSize.Height;
            var position = slider.TranslatePoint(default, control);
            var changes = new List<int>();
            control.SpeedChanged += changes.Add;

            void Check(DragPace? pace, string text)
            {
                control.ShowDrag(pace);
                Dispatcher.UIThread.RunJobs();
                Assert.True(label.IsEffectivelyVisible);
                Assert.Equal(text, label.Text);
                Assert.True(label.TextLayout.Width <= label.Bounds.Width);
                Assert.Equal(height, control.DesiredSize.Height);
                Assert.Equal(position, slider.TranslatePoint(default, control));
            }

            Assert.False(control.Analog);
            control.Analog = true;
            Check(null, "Base pace");
            Assert.False(value.IsEffectivelyVisible);
            Assert.False(unit.IsEffectivelyVisible);
            Assert.Equal("Average words per minute", AutomationProperties.GetName(slider));
            Check(new(210, false), "Faster");
            Check(new(135, false), "Slower");
            Check(new(200, true), "Rewinding");
            Check(new(200, false), "Base pace");
            Check(new(750, false), "Faster");
            Check(null, "Base pace");
            Assert.Empty(changes);
            Assert.Equal(200, control.Speed);

            control.Adaptive = false;
            control.Speed = 225;
            Assert.Equal(225, Assert.Single(changes));
            Assert.Equal("Words per minute", AutomationProperties.GetName(slider));
            control.Analog = false;
            control.ShowDrag(new(500, false));
            Assert.False(label.IsEffectivelyVisible);
            Assert.True(value.IsEffectivelyVisible && unit.IsEffectivelyVisible);
            Assert.Equal("225", value.Text);
            Assert.Equal("WPM", unit.Text);
        }
        finally { window.Close(); }
    }
}

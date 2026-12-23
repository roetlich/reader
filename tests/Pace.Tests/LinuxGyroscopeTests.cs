using System.Numerics;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Pace.Core;
using Pace.Desktop;

namespace Pace.Tests;

[Trait("Category", "integration")]
public sealed class LinuxGyroscopeTests
{
    [AvaloniaFact]
    public async Task IioUsesAccessibleAxesAndAppliesOffsetsBeforeScaling()
    {
        var root = Directory.CreateTempSubdirectory();
        LinuxGyroscope? gyro = null;
        try
        {
            var device = root.CreateSubdirectory("iio:device0");
            void Channel(string name, string value) => File.WriteAllText(Path.Combine(device.FullName, "in_anglvel_" + name), value + "\n");
            Channel("scale", "0.01");
            Channel("x_raw", "100");
            Assert.Null(LinuxGyroscope.Find(root.FullName));
            Channel("y_raw", "-30");
            Channel("z_raw", "20");
            Channel("y_scale", "0.125");
            Channel("y_offset", "6");
            Channel("z_scale", "0.025");
            gyro = LinuxGyroscope.Find(root.FullName);
            Assert.NotNull(gyro);
            var first = new TaskCompletionSource<MotionSample>(TaskCreationOptions.RunContinuationsAsynchronously);
            gyro.Start(sample =>
            {
                Dispatcher.UIThread.VerifyAccess();
                first.TrySetResult(sample);
            });
            var reading = await first.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
            Assert.Equal(new Vector3(1, -3, 0.5f), reading.RadiansPerSecond);
        }
        finally
        {
            gyro?.Stop();
            root.Delete(recursive: true);
        }
    }
}

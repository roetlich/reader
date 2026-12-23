#if WINDOWS
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using Pace.Core;
using Windows.Devices.Sensors;

namespace Pace.Desktop;

internal sealed class WindowsGyroscope : IMotionSource
{
    private readonly Gyrometer _sensor;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private Action<MotionSample>? _report;

    private WindowsGyroscope(Gyrometer sensor)
    {
        _sensor = sensor;
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(33u, sensor.MinimumReportInterval));
        _timer.Tick += (_, _) => Sample();
    }

    public static WindowsGyroscope? Find()
    {
        try { return Gyrometer.GetDefault() is { } sensor ? new(sensor) : null; }
        catch (Exception ex) when (Unavailable(ex)) { return null; }
    }

    public bool Available { get; private set; } = true;

    public void Start(Action<MotionSample> report)
    {
        if (!Available) return;
        try
        {
            // WinRT permits polling at the UI refresh rate. Never queue a backlog of sensor events.
            _sensor.ReportInterval = (uint)_timer.Interval.TotalMilliseconds;
            _report = report;
            _timer.Start();
        }
        catch (Exception ex) when (Unavailable(ex)) { Available = false; }
    }

    private void Sample()
    {
        GyrometerReading? reading;
        try { reading = _sensor.GetCurrentReading(); }
        catch (Exception ex) when (Unavailable(ex))
        {
            Available = false;
            Stop();
            return;
        }
        if (reading is null) return;
        var degrees = new Vector3((float)reading.AngularVelocityX, (float)reading.AngularVelocityY,
            (float)reading.AngularVelocityZ);
        var lifetime = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var rotation = lifetime?.MainWindow?.Screens.Primary?.CurrentOrientation switch
        {
            ScreenOrientation.Portrait => 90,
            ScreenOrientation.LandscapeFlipped => 180,
            ScreenOrientation.PortraitFlipped => 270,
            _ => 0
        };
        _report?.Invoke(new(degrees * (MathF.PI / 180), Vector3.Zero, rotation));
    }

    public void Stop()
    {
        _timer.Stop();
        _report = null;
        // Release the driver's sampling request when playback pauses or the window deactivates.
        try { _sensor.ReportInterval = 0; }
        catch (Exception ex) when (Unavailable(ex)) { Available = false; }
    }

    private static bool Unavailable(Exception ex) => ex is COMException or UnauthorizedAccessException
        or InvalidOperationException or NotSupportedException;
}
#endif

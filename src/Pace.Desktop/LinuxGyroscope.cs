using System.Globalization;
using System.Numerics;
using Avalonia.Threading;
using Microsoft.Win32.SafeHandles;
using Pace.Core;

namespace Pace.Desktop;

// Linux tablets with a readable Industrial I/O gyroscope expose angular velocity in rad/s after scaling.
internal sealed class LinuxGyroscope(string directory, Vector3 scale, Vector3 offset) : IMotionSource
{
    private CancellationTokenSource? _reading;
    public bool Available { get; private set; } = true;

    public static LinuxGyroscope? Find(string devices = "/sys/bus/iio/devices")
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists(devices)) return null;
        try
        {
            foreach (var path in Directory.EnumerateDirectories(devices, "iio:device*"))
            {
                if (Probe(path) is { } gyro) return gyro;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static LinuxGyroscope? Probe(string path)
    {
        try
        {
            if (!File.Exists(Path.Combine(path, "in_anglvel_x_raw"))) return null;
            var scale = Vector3.Zero;
            var offset = Vector3.Zero;
            const string axes = "xyz";
            for (var i = 0; i < axes.Length; i++)
            {
                var channel = Path.Combine(path, $"in_anglvel_{axes[i]}_");
                // Check access, not just existence. Wait until playback to start taking samples.
                using var handle = File.OpenHandle(channel + "raw");
                scale[i] = Calibration(path, channel, "scale");
                offset[i] = Calibration(path, channel, "offset");
                if (scale[i] <= 0 || !float.IsFinite(scale[i]) || !float.IsFinite(offset[i])) return null;
            }
            return new(path, scale, offset);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            // An inaccessible or incomplete device doesn't exclude another usable gyroscope.
            return null;
        }
    }

    private static float Calibration(string directory, string channel, string name)
    {
        var file = File.Exists(channel + name) ? channel + name : Path.Combine(directory, "in_anglvel_" + name);
        return File.Exists(file) ? float.Parse(File.ReadAllText(file), CultureInfo.InvariantCulture) : 0;
    }

    public void Start(Action<MotionSample> report)
    {
        if (!Available) return;
        Stop();
        var request = _reading = new CancellationTokenSource();
        _ = ReadSamplesAsync(request, report);
    }

    private async Task ReadSamplesAsync(CancellationTokenSource request, Action<MotionSample> report)
    {
        try
        {
            var cancel = request.Token;
            await Task.Run(async () =>
            {
                using var x = File.OpenHandle(Path.Combine(directory, "in_anglvel_x_raw"));
                using var y = File.OpenHandle(Path.Combine(directory, "in_anglvel_y_raw"));
                using var z = File.OpenHandle(Path.Combine(directory, "in_anglvel_z_raw"));
                using var interval = new PeriodicTimer(TimeSpan.FromMilliseconds(33));
                while (await interval.WaitForNextTickAsync(cancel))
                {
                    var spin = (new Vector3(Read(x), Read(y), Read(z)) + offset) * scale;
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (!cancel.IsCancellationRequested) report(new(spin, Vector3.Zero, 0));
                    }, DispatcherPriority.Background);
                }
            }, cancel);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_reading == request) Available = false;
        }
        finally
        {
            // Dispose on the originating UI context, serialized with Start and Stop.
            if (_reading == request) _reading = null;
            request.Dispose();
        }
    }

    public void Stop() => _reading?.Cancel();

    private static float Read(SafeFileHandle channel)
    {
        Span<byte> bytes = stackalloc byte[64];
        var count = RandomAccess.Read(channel, bytes, 0);
        return float.TryParse(bytes[..count], CultureInfo.InvariantCulture, out var value) ? value : 0;
    }
}

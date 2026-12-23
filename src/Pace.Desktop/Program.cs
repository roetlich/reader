using Avalonia;
using Pace.Core;

namespace Pace.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => AppBuilder.Configure(() => new App { Motion = FindGyroscope() })
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace()
        .StartWithClassicDesktopLifetime(args);

    private static IMotionSource? FindGyroscope()
    {
#if WINDOWS
        return WindowsGyroscope.Find();
#else
        return LinuxGyroscope.Find();
#endif
    }
}

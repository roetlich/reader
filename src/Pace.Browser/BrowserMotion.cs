using System.Numerics;
using System.Runtime.InteropServices.JavaScript;
using Pace.Core;

namespace Pace.Browser;

internal sealed partial class BrowserMotion : IMotionSource
{
    private Vector3 _linear;

    [JSImport("globalThis.pace.hasMotion")]
    private static partial bool HasMotion();

    [JSImport("globalThis.pace.watchMotion")]
    private static partial void Watch(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<double, double, double> acceleration,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<double, double, double> rotation);

    [JSImport("globalThis.pace.screenDegrees")]
    private static partial int ScreenDegrees();

    [JSImport("globalThis.pace.stopMotion")]
    public static partial void StopMotion();

    public bool Available => HasMotion();

    public void Start(Action<MotionSample> report) => Watch(
        (x, y, z) => _linear = new((float)x, (float)y, (float)z),
        (x, y, z) => report(new(new((float)x, (float)y, (float)z), _linear, ScreenDegrees())));

    public void Stop() => StopMotion();
}

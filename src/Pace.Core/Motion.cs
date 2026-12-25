using System.Numerics;

namespace Pace.Core;

// Sensor coordinates: x right, y up, z out of the screen. No absolute orientation or location is stored.
public readonly record struct MotionSample(Vector3 RadiansPerSecond, Vector3 LinearAcceleration, int ScreenDegrees);

public interface IMotionSource
{
    bool Available { get; }
    // Start from the play gesture. The callback runs on the UI thread, only while subscribed.
    void Start(Action<MotionSample> report);
    void Stop();
}

public sealed class MotionFilter
{
    public const float MaxTravel = 16;
    private Vector2 _left, _right;

    public void Reset() => _left = _right = Vector2.Zero;

    public (Vector2 Left, Vector2 Right) Update(MotionSample sample, double seconds)
    {
        var spin = Rotate(sample.RadiansPerSecond, sample.ScreenDegrees);
        var acceleration = Rotate(sample.LinearAcceleration, sample.ScreenDegrees);
        // Approximate forward motion for a tilted, forward-facing phone. A roll moves the sides oppositely.
        var sway = new Vector2(14 * spin.Y - 6 * acceleration.X,
            14 * spin.X + 4.5f * (acceleration.Y - acceleration.Z));
        var roll = new Vector2(0, 12 * spin.Z);
        var blend = 1 - MathF.Exp(-(float)seconds / 0.08f);
        _left = Smooth(_left, sway - roll, blend);
        _right = Smooth(_right, sway + roll, blend);
        return (_left, _right);
    }

    private static Vector2 Smooth(Vector2 previous, Vector2 target, float blend)
    {
        var length = target.LengthSquared();
        if (!float.IsFinite(length) || length < 0.36f) target = Vector2.Zero;
        else if (length > MaxTravel * MaxTravel) target *= MaxTravel / MathF.Sqrt(length);
        return Vector2.Lerp(previous, target, blend);
    }

    private static Vector3 Rotate(Vector3 v, int degrees) => degrees switch
    {
        90 => new(-v.Y, v.X, v.Z),
        180 => new(-v.X, -v.Y, v.Z),
        270 or -90 => new(v.Y, -v.X, v.Z),
        _ => v
    };
}

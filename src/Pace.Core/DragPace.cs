namespace Pace.Core;

public readonly record struct DragPace(int WordsPerMinute, bool Reverse)
{
    private const double DeadZone = 0.06;
    public const double RewindThreshold = 0.75;
    public const int MaxRewindSpeed = 200;

    public static DragPace FromDrag(int baseSpeed, double delta, double reach)
    {
        baseSpeed = Math.Clamp(baseSpeed, ReaderSettings.MinSpeed, ReaderSettings.MaxSpeed);
        var travel = reach > 0 ? Math.Clamp(delta / reach, -1, 1) : 0;

        // Leave most of the acceleration for the end of the throw, so small
        // adjustments around the base are much finer than the slider ticks.
        if (travel > DeadZone)
        {
            var t = (travel - DeadZone) / (1 - DeadZone);
            return new((int)Math.Round(double.Lerp(baseSpeed, ReaderSettings.MaxSpeed, t * t)), false);
        }

        // Ease down to the slowest forward beat and start stepping back at
        // that same interval. Even a fast reader can pick out a single word.
        if (travel < -RewindThreshold)
        {
            var t = (-travel - RewindThreshold) / (1 - RewindThreshold);
            return new(Ease(ReaderSettings.MinSpeed, MaxRewindSpeed, t), true);
        }
        if (travel < -DeadZone)
        {
            var t = (-travel - DeadZone) / (RewindThreshold - DeadZone);
            return new(Ease(baseSpeed, ReaderSettings.MinSpeed, t), false);
        }
        return new(baseSpeed, false);
    }

    private static int Ease(int from, int to, double t) => (int)Math.Round(double.Lerp(from, to, t * t * (3 - 2 * t)));
}

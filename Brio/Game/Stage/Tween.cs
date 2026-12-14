using System;

namespace Brio.Game.Stage;

public enum TweenCurve
{
    Linear,
    EaseInOut,
}

public struct Tween(float from, float to, double duration, TweenCurve curve)
{
    public double Elapsed { get; private set; }

    public readonly bool Done => Elapsed >= duration;

    public readonly float Value
    {
        get
        {
            if(duration <= 0 || Elapsed >= duration)
                return to;

            var t = Elapsed / duration;
            if(curve == TweenCurve.EaseInOut)
                t = t * t * (3 - 2 * t);

            return (float)(from + (to - from) * t);
        }
    }

    public void Advance(double deltaSeconds) => Elapsed = Math.Min(duration, Elapsed + Math.Max(0, deltaSeconds));
}

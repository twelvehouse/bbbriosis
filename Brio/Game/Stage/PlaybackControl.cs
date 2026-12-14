using System;

namespace Brio.Game.Stage;

public enum PlaybackMode
{
    Normal,
    Slow,
    Stop,
    Ramp,
    Reverse,
}

public sealed class PlaybackSettings
{
    public PlaybackMode Mode { get; set; }
    public float Start { get; set; }
    public float Duration { get; set; } = 3;
    public float Factor { get; set; } = 0.5f;
    public float RampTo { get; set; } = 2;
}

public static class PlaybackControl
{
    public static bool Active(PlaybackSettings s, double t) => t >= s.Start && (s.Mode == PlaybackMode.Ramp || s.Mode == PlaybackMode.Reverse || t < s.Start + s.Duration);

    public static float SpeedFactor(PlaybackSettings? s, double t)
    {
        if(s == null || s.Mode == PlaybackMode.Normal || !Active(s, t))
            return 1;

        return s.Mode switch
        {
            PlaybackMode.Slow => s.Factor,
            PlaybackMode.Stop => 0,
            PlaybackMode.Ramp => 1 + (s.RampTo - 1) * (float)Math.Clamp((t - s.Start) / Math.Max(0.001, s.Duration), 0, 1),
            PlaybackMode.Reverse => -1,
            _ => 1,
        };
    }
}

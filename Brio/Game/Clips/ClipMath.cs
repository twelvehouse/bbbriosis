using Brio.Game.Stage;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Brio.Game.Clips;

public static class ClipMath
{
    public const double MinimumLength = 0.1;
    public const double LastFrameMargin = 0.001;

    public static double AnimationTime(AnimationClip clip, double timelineTime, double animationDuration)
    {
        var elapsed = clip.AnimationOffset + clip.Speed * PlaybackElapsed(clip.Playback, timelineTime - clip.Start);
        return clip.LoopAnimation ? Wrap(elapsed, animationDuration) : Math.Clamp(elapsed, 0, Math.Max(0, animationDuration - LastFrameMargin));
    }

    public static double PlaybackElapsed(PlaybackSettings? s, double t)
    {
        if(t <= 0)
            return 0;

        if(s == null || s.Mode == PlaybackMode.Normal || t <= s.Start)
            return t;

        double a = s.Start, d = Math.Max(0, s.Duration), x = t - a;
        switch(s.Mode)
        {
            case PlaybackMode.Slow:
            case PlaybackMode.Stop:
                var factor = s.Mode == PlaybackMode.Stop ? 0 : s.Factor;
                return x <= d ? a + x * factor : a + d * factor + (x - d);

            case PlaybackMode.Ramp:
                var rise = s.RampTo - 1;
                if(d <= 0)
                    return a + x * s.RampTo;
                return x <= d ? a + x + rise * x * x / (2 * d) : a + d + rise * d / 2 + s.RampTo * (x - d);

            case PlaybackMode.Reverse:
                return a - x;
        }

        return t;
    }

    public static double LoopSecondsOrLength(double animationDuration, double speed, double fallback) =>
        animationDuration > 0 && speed > 0 ? animationDuration / speed : fallback;

    public static double Wrap(double time, double duration)
    {
        if(duration <= 0)
            return 0;

        var wrapped = time % duration;
        return wrapped < 0 ? wrapped + duration : wrapped;
    }

    public static (double Min, double Max) FreeSpace(ClipTrack track, AnimationClip clip)
    {
        var previous = track.Clips.Where(c => c != clip && c.Start < clip.Start).Select(c => c.End).DefaultIfEmpty(0).Max();
        var next = track.Clips.Where(c => c != clip && c.Start >= clip.Start).Select(c => c.Start).DefaultIfEmpty(double.MaxValue).Min();
        return (previous, next);
    }

    public static void MoveTo(ClipTrack track, AnimationClip clip, double start)
    {
        var (min, max) = FreeSpace(track, clip);
        clip.Start = Math.Clamp(start, min, Math.Max(min, max - clip.Length));
    }

    public static void ResizeEnd(ClipTrack track, AnimationClip clip, double end)
    {
        var (_, max) = FreeSpace(track, clip);
        clip.Length = Math.Clamp(end, clip.Start + MinimumLength, Math.Max(clip.Start + MinimumLength, max)) - clip.Start;
    }

    public static void ResizeStart(ClipTrack track, AnimationClip clip, double start)
    {
        var (min, _) = FreeSpace(track, clip);
        var end = clip.End;
        clip.Start = Math.Clamp(start, min, end - MinimumLength);
        clip.Length = end - clip.Start;
    }

    public static (double Min, double Max) GroupRange(ClipTimeline timeline, ISet<AnimationClip> moving)
    {
        double min = double.MinValue, max = double.MaxValue;
        foreach(var track in timeline.Tracks)
        {
            foreach(var clip in track.Clips.Where(moving.Contains))
            {
                var staying = track.Clips.Where(c => !moving.Contains(c)).ToList();
                var previous = staying.Where(c => c.Start < clip.Start).Select(c => c.End).DefaultIfEmpty(0).Max();
                var next = staying.Where(c => c.Start >= clip.Start).Select(c => c.Start).DefaultIfEmpty(double.MaxValue).Min();
                min = Math.Max(min, previous - clip.Start);
                max = Math.Min(max, next - clip.End);
            }
        }
        return (min, Math.Max(min, max));
    }

    public static AnimationClip? SwapWithNeighbour(ClipTrack track, AnimationClip clip, bool later)
    {
        var ordered = track.Ordered().ToList();
        var index = ordered.IndexOf(clip) + (later ? 1 : -1);
        if(index < 0 || index >= ordered.Count)
            return null;

        var other = ordered[index];
        var (first, second) = later ? (clip, other) : (other, clip);
        var gap = second.Start - first.End;
        var start = first.Start;
        second.Start = start;
        first.Start = start + second.Length + gap;
        return other;
    }

    public static AnimationClip? AddAt(ClipTrack track, double time, double preferredLength)
    {
        if(track.At(time) != null)
            return null;

        var next = track.Clips.Where(c => c.Start > time).Select(c => c.Start).DefaultIfEmpty(double.MaxValue).Min();
        var length = Math.Min(preferredLength, next - time);
        if(length < MinimumLength)
            return null;

        var clip = new AnimationClip { Start = time, Length = length };
        track.Clips.Add(clip);
        return clip;
    }
}

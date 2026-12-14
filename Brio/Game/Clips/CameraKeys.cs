using Brio.Game.Stage;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Brio.Game.Clips;

public sealed class CameraKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public double Time { get; set; }
    public float[] Position { get; set; } = [0, 0, 0];
    public float[] Rotation { get; set; } = [0, 0, 0];
    public float Roll { get; set; }
    public float FoV { get; set; }
    public float[] Pan { get; set; } = [0, 0];
    public TweenCurve Ease { get; set; } = TweenCurve.EaseInOut;
}

public sealed class CameraTrack
{
    public List<CameraKey> Keys { get; set; } = [];

    public IEnumerable<CameraKey> Ordered() => Keys.OrderBy(k => k.Time);
}

public readonly record struct CameraPose(Vector3 Position, Vector3 Rotation, float Roll, float FoV, Vector2 Pan)
{
    public static CameraPose From(CameraKey key) => new(
        new Vector3(key.Position[0], key.Position[1], key.Position[2]),
        new Vector3(key.Rotation[0], key.Rotation[1], key.Rotation[2]),
        key.Roll, key.FoV, new Vector2(key.Pan[0], key.Pan[1]));

    public void WriteTo(CameraKey key)
    {
        key.Position = [Position.X, Position.Y, Position.Z];
        key.Rotation = [Rotation.X, Rotation.Y, Rotation.Z];
        key.Roll = Roll;
        key.FoV = FoV;
        key.Pan = [Pan.X, Pan.Y];
    }
}

public static class CameraMath
{
    public const double SameTime = 0.001;

    public static CameraPose? Evaluate(CameraTrack track, double time)
    {
        var keys = track.Ordered().ToList();
        if(keys.Count == 0)
            return null;

        var next = keys.FindIndex(k => k.Time > time);
        if(next == 0)
            return CameraPose.From(keys[0]);
        if(next < 0)
            return CameraPose.From(keys[^1]);

        var a = keys[next - 1];
        var b = keys[next];
        var t = (float)Math.Clamp((time - a.Time) / (b.Time - a.Time), 0, 1);
        if(a.Ease == TweenCurve.EaseInOut)
            t = t * t * (3 - 2 * t);

        var from = CameraPose.From(a);
        var to = CameraPose.From(b);
        return new CameraPose(
            Vector3.Lerp(from.Position, to.Position, t),
            new Vector3(LerpAngle(from.Rotation.X, to.Rotation.X, t), LerpAngle(from.Rotation.Y, to.Rotation.Y, t), LerpAngle(from.Rotation.Z, to.Rotation.Z, t)),
            LerpAngle(from.Roll, to.Roll, t),
            from.FoV + (to.FoV - from.FoV) * t,
            Vector2.Lerp(from.Pan, to.Pan, t));
    }

    public static CameraKey SetKey(CameraTrack track, double time, CameraPose pose)
    {
        var key = track.Keys.FirstOrDefault(k => Math.Abs(k.Time - time) < SameTime);
        if(key == null)
            track.Keys.Add(key = new CameraKey { Time = time });
        pose.WriteTo(key);
        return key;
    }

    public static float LerpAngle(float from, float to, float t)
    {
        var delta = (to - from) % MathF.Tau;
        if(delta > MathF.PI)
            delta -= MathF.Tau;
        else if(delta < -MathF.PI)
            delta += MathF.Tau;
        return from + delta * t;
    }
}

using Brio.Game.Stage;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Brio.Game.Clips;

public sealed class AnimationClip
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public double Start { get; set; }
    public double Length { get; set; } = 3;
    public ushort Animation { get; set; }
    public float Speed { get; set; } = 1;
    public bool LoopAnimation { get; set; } = true;
    public double AnimationOffset { get; set; }
    public PlaybackSettings? Playback { get; set; }
    public bool OwnLook { get; set; }
    public RoleLook Look { get; set; } = new();
    public double BlendIn { get; set; } = 0.5;

    [JsonIgnore]
    public double End => Start + Length;

    public AnimationClip DuplicateAt(double start, double length)
    {
        var copy = JsonSerializer.Deserialize<AnimationClip>(JsonSerializer.Serialize(this, ClipTimeline.JsonOptions), ClipTimeline.JsonOptions)!;
        copy.Id = Guid.NewGuid();
        copy.Start = start;
        copy.Length = length;
        return copy;
    }
}

public sealed class ClipTrack
{
    public string ActorName { get; set; } = "";
    public List<AnimationClip> Clips { get; set; } = [];
    public RoleLook BaseLook { get; set; } = new();

    public AnimationClip? At(double time) => Clips.FirstOrDefault(c => time >= c.Start && time < c.End);

    public RoleLook LookAt(AnimationClip? clip) => clip is { OwnLook: true } ? clip.Look : BaseLook;

    public IEnumerable<AnimationClip> Ordered() => Clips.OrderBy(c => c.Start);
}

public sealed class ClipTimeline
{
    public List<ClipTrack> Tracks { get; set; } = [];
    public CameraTrack? Camera { get; set; }
    [JsonIgnore]
    public double Length => Tracks.SelectMany(t => t.Clips).Select(c => c.End)
        .Concat(Camera?.Keys.Select(k => k.Time) ?? []).DefaultIfEmpty(0).Max();
    [JsonIgnore]
    public bool IsEmpty => Tracks.Count == 0 && Camera == null;
    public bool Loop { get; set; } = true;
    public bool Snap { get; set; } = true;
    public double SnapStep { get; set; } = 0.5;

    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public bool RelativePositions { get; set; }

    public string ToJson(Vector3 origin)
    {
        var copy = JsonSerializer.Deserialize<ClipTimeline>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)!;
        copy.Shift(-origin);
        copy.RelativePositions = true;
        return JsonSerializer.Serialize(copy, JsonOptions);
    }

    public static ClipTimeline? FromJson(string json, Vector3 origin)
    {
        var timeline = JsonSerializer.Deserialize<ClipTimeline>(json, JsonOptions);
        if(timeline is { RelativePositions: true })
        {
            timeline.Shift(origin);
            timeline.RelativePositions = false;
        }
        return timeline;
    }

    private void Shift(Vector3 by)
    {
        foreach(var look in Tracks.SelectMany(t => t.Clips.Select(c => c.Look).Append(t.BaseLook)))
        {
            if(look.Pose is { Model.Length: >= 3 } pose)
                Add(pose.Model, by);
            if(look.LookAt is { } lookAt)
            {
                Add(lookAt.Eyes, by);
                Add(lookAt.Body, by);
                Add(lookAt.Head, by);
            }
        }
        foreach(var key in Camera?.Keys ?? [])
            Add(key.Position, by);

        static void Add(float[] v, Vector3 by)
        {
            if(v.Length < 3)
                return;
            v[0] += by.X;
            v[1] += by.Y;
            v[2] += by.Z;
        }
    }

    public double SnapTime(double time) => Snap && SnapStep > 0 ? Math.Round(time / SnapStep) * SnapStep : time;
}

using Brio.Capabilities.Actor;
using Brio.Capabilities.Posing;
using Brio.Entities.Actor;
using Brio.Game.Actor.Extensions;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace Brio.Game.Clips;

public sealed class ClipTrace(string folder)
{
    private const int MaxFrames = 6000;
    private static readonly string[] Bones = ["n_hara", "j_kosi", "j_sebo_b", "j_kao", "j_te_r", "j_asi_c_l"];

    private readonly StringBuilder _text = new();
    private readonly Dictionary<(string, string), Quaternion> _lastRotation = [];
    private readonly Dictionary<string, Vector3> _lastHara = [];
    private readonly Dictionary<string, (Vector3 Position, float Rotation)> _lastWorld = [];
    private int _frames;

    public bool IsRecording { get; private set; }
    public string? LastFile { get; private set; }

    public void Start()
    {
        _text.Clear();
        _lastRotation.Clear();
        _lastHara.Clear();
        _lastWorld.Clear();
        _frames = 0;
        _text.Append("frame\tdt\ttime\tplaying\tactor\tclip\tsinceSwitch\tblendW\tblendBones\toverall\tspeedOverride\theldExpr\tslotIds(0,1,2,3,7)\tslotSpeeds(0,1,2,3,7)\tcontrols(localTime/duration)");
        foreach(var bone in Bones)
            _text.Append($"\t{bone}_deg");
        _text.AppendLine("\tn_hara_move\tworld_move\tworld_turn_deg");
        IsRecording = true;
    }

    public void Stop()
    {
        if(!IsRecording)
            return;

        IsRecording = false;
        Directory.CreateDirectory(folder);
        LastFile = Path.Combine(folder, $"trace-{DateTime.Now:yyyyMMdd-HHmmss}.tsv");
        File.WriteAllText(LastFile, _text.ToString());
        _text.Clear();
    }

    public unsafe void Record(double dt, double time, bool playing, ActorEntity actor, ActionTimelineCapability timeline, AnimationClip? clip, double sinceSwitch)
    {
        var line = new StringBuilder();
        line.Append($"{_frames}\t{dt:F4}\t{time:F3}\t{(playing ? 1 : 0)}\t{actor.FriendlyName}\t{clip?.Animation ?? 0}\t{sinceSwitch:F3}");

        var posing = actor.TryGetCapability<SkeletonPosingCapability>(out var p) ? p : null;
        line.Append($"\t{posing?.PoseBlendWeight ?? 0:F3}\t{posing?.PoseBlendMatchedBones ?? 0}");

        var chara = timeline.Character.Native();
        var sequencer = &chara->Timeline.TimelineSequencer;
        int[] slots = [0, 1, 2, 3, 7];
        line.Append($"\t{chara->Timeline.OverallSpeed:F2}\t{timeline.SpeedMultiplierOverride?.ToString("F2") ?? "-"}\t{timeline.HeldExpression}");
        line.Append('\t').AppendJoin(',', Array.ConvertAll(slots, s => sequencer->TimelineIds[s].ToString()));
        line.Append('\t').AppendJoin(',', Array.ConvertAll(slots, s => sequencer->TimelineSpeeds[s].ToString("F2")));

        line.Append('\t').Append(Controls(chara));

        foreach(var name in Bones)
        {
            var bone = posing?.CharacterSkeleton?.GetFirstVisibleBone(name);
            if(bone == null)
            {
                line.Append("\t-");
                continue;
            }

            var rotation = bone.LastTransform.Rotation;
            var key = (actor.FriendlyName, name);
            var degrees = _lastRotation.TryGetValue(key, out var last)
                ? 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(last, rotation)), 0, 1)) * 180 / MathF.PI
                : 0;
            _lastRotation[key] = rotation;
            line.Append($"\t{degrees:F2}");

            if(name == "n_hara")
            {
                var position = bone.LastTransform.Position;
                var move = _lastHara.TryGetValue(actor.FriendlyName, out var lastPosition) ? Vector3.Distance(lastPosition, position) : 0;
                _lastHara[actor.FriendlyName] = position;
                line.Append($"\t{move:F4}");
            }
        }

        var worldPosition = timeline.Character.Position;
        var facing = timeline.Character.Rotation;
        var world = _lastWorld.TryGetValue(actor.FriendlyName, out var lastWorld)
            ? $"{Vector3.Distance(lastWorld.Position, worldPosition):F4}\t{MathF.Abs(facing - lastWorld.Rotation) * 180 / MathF.PI:F2}"
            : "0\t0";
        _lastWorld[actor.FriendlyName] = (worldPosition, facing);
        line.Append('\t').Append(world);

        _text.AppendLine(line.ToString());
    }

    public void EndFrame()
    {
        if(IsRecording && ++_frames >= MaxFrames)
            Stop();
    }

    private static unsafe string Controls(FFXIVClientStructs.FFXIV.Client.Game.Character.Character* chara)
    {
        var drawObject = chara->GameObject.DrawObject;
        if(drawObject == null || drawObject->Object.GetObjectType() != ObjectType.CharacterBase)
            return "-";

        var skeleton = ((CharacterBase*)drawObject)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletonCount <= 0)
            return "-";

        var animated = skeleton->PartialSkeletons[0].GetHavokAnimatedSkeleton(0);
        if(animated == null)
            return "-";

        var parts = new List<string>();
        for(var c = 0; c < animated->AnimationControls.Length; c++)
        {
            var control = animated->AnimationControls[c].Value;
            if(control == null || control->hkaAnimationControl.Binding.ptr == null || control->hkaAnimationControl.Binding.ptr->Animation.ptr == null)
                continue;
            parts.Add($"{control->hkaAnimationControl.LocalTime:F2}/{control->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration:F2}");
        }
        return string.Join(" ", parts);
    }
}

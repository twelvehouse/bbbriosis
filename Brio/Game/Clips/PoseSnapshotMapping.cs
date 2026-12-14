using Brio.Core;
using Brio.Game.Posing;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static Brio.Game.Clips.PoseSnapshot;

namespace Brio.Game.Clips;

public static class PoseSnapshotMapping
{
    public static PoseSnapshot Capture(PoseInfo pose, Transform model) => new()
    {
        Model = Pack(model),
        Bones = pose.AllPoses.Select(ToEntry).Where(IsEdited).ToList(),
    };

    public static PoseInfo ToPoseInfo(this PoseSnapshot snapshot)
    {
        var pose = new PoseInfo();
        foreach(var entry in snapshot.Bones)
        {
            var bone = pose.GetPoseInfo(new BonePoseInfoId(entry.Bone, entry.Partial, (PoseInfoSlot)entry.Slot));
            bone.DefaultPropagation = (TransformComponents)entry.DefaultPropagation;
            bone.MirrorMode = (PoseMirrorMode)entry.Mirror;
            if(entry.DefaultIk is { } defaultIk)
                bone.DefaultIK = ToIk(defaultIk);
            foreach(var stack in entry.Stacks)
                bone.Stacks.Add(ToInfo(stack));
            if(entry.Follow is { } f)
            {
                bone.Follow = new BoneFollowInfo
                {
                    Enabled = f.Enabled,
                    AnchorId = f.Anchor,
                    FollowPosition = f.Position,
                    FollowRotation = f.Rotation,
                    FollowScale = f.Scale,
                };
            }
        }
        return pose;
    }

    public static PoseInfo Mix(PoseInfo from, PoseInfo to, float t)
    {
        var a = from.AllPoses.ToDictionary(b => b.Id);
        var b = to.AllPoses.ToDictionary(b => b.Id);
        var result = new PoseInfo();
        foreach(var id in a.Keys.Union(b.Keys))
        {
            var source = b.GetValueOrDefault(id) ?? a[id];
            var start = Combined(a.GetValueOrDefault(id));
            var end = Combined(b.GetValueOrDefault(id));
            var bone = result.GetPoseInfo(id);
            bone.DefaultPropagation = source.DefaultPropagation;
            bone.DefaultIK = source.DefaultIK;
            bone.MirrorMode = source.MirrorMode;
            bone.Follow = b.GetValueOrDefault(id)?.Follow;

            var mixed = new Transform
            {
                Position = Vector3.Lerp(start.Position, end.Position, t),
                Rotation = Quaternion.Normalize(Quaternion.Slerp(start.Rotation, end.Rotation, t)),
                Scale = Vector3.Lerp(start.Scale, end.Scale, t),
            };
            if(!mixed.IsApproximatelySame(Transform.Identity))
            {
                var propagate = source.Stacks.Count > 0 ? source.Stacks[0].PropagateComponents : source.DefaultPropagation;
                bone.Stacks.Add(new BonePoseTransformInfo(propagate, Ik(b.GetValueOrDefault(id)) ?? Ik(a.GetValueOrDefault(id)) ?? BoneIKInfo.Disabled, mixed));
            }
        }
        return result;
    }

    private static BoneIKInfo? Ik(BonePoseInfo? bone)
        => bone?.Stacks.Take(bone.Stacks.Count - bone.TransientStackCount).Where(s => s.IKInfo.Enabled).Select(s => (BoneIKInfo?)s.IKInfo).LastOrDefault();

    private static Transform Combined(BonePoseInfo? bone)
    {
        var total = Transform.Identity;
        if(bone == null)
            return total;
        for(var i = 0; i < bone.Stacks.Count - bone.TransientStackCount; i++)
            total += bone.Stacks[i].Transform;
        return total;
    }

    public static bool TryGetModel(this PoseSnapshot snapshot, out Transform model)
    {
        var v = snapshot.Model;
        model = v.Length < 10 ? default : Unpack(v);
        return v.Length >= 10;
    }

    private static BoneEntry ToEntry(BonePoseInfo bone) => new()
    {
        Bone = bone.Name,
        Partial = bone.Partial,
        Slot = (int)bone.Slot,
        DefaultPropagation = (int)bone.DefaultPropagation,
        Mirror = (int)bone.MirrorMode,
        DefaultIk = ToEntry(bone.DefaultIK).SameAs(ToEntry(BoneIKInfo.CalculateDefault(bone.Name))) ? null : ToEntry(bone.DefaultIK),
        Stacks = bone.Stacks.Take(bone.Stacks.Count - bone.TransientStackCount).Select(ToEntry).ToList(),
        Follow = bone.Follow is { } f
            ? new FollowEntry { Enabled = f.Enabled, Anchor = f.AnchorId, Position = f.FollowPosition, Rotation = f.FollowRotation, Scale = f.FollowScale }
            : null,
    };

    private static bool IsEdited(BoneEntry entry) =>
        entry.Stacks.Count > 0 || entry.Follow != null || entry.Mirror != (int)PoseMirrorMode.None || entry.DefaultIk != null
        || entry.DefaultPropagation != (int)(TransformComponents.Position | TransformComponents.Rotation);

    private static StackEntry ToEntry(BonePoseTransformInfo info) => new()
    {
        Propagate = (int)info.PropagateComponents,
        Transform = Pack(info.Transform),
        Ik = ToEntry(info.IKInfo),
    };

    private static IkEntry ToEntry(BoneIKInfo ik) => ik.SolverOptions.Match(
        ccd => new IkEntry { Enabled = ik.Enabled, EnforceConstraints = ik.EnforceConstraints, Ccd = [ccd.Depth, ccd.Iterations] },
        two => new IkEntry
        {
            Enabled = ik.Enabled,
            EnforceConstraints = ik.EnforceConstraints,
            TwoJoint = [two.FirstBone, two.SecondBone, two.EndBone, two.RotationAxis.X, two.RotationAxis.Y, two.RotationAxis.Z],
        });

    private static BonePoseTransformInfo ToInfo(StackEntry entry) =>
        new((TransformComponents)entry.Propagate, ToIk(entry.Ik), Unpack(entry.Transform));

    private static BoneIKInfo ToIk(IkEntry entry)
    {
        var ik = new BoneIKInfo { Enabled = entry.Enabled, EnforceConstraints = entry.EnforceConstraints };
        if(entry.TwoJoint is { Length: 6 } j && j.All(float.IsFinite))
        {
            ik.SolverOptions = new BoneIKInfo.TwoJointOptions
            {
                FirstBone = Math.Clamp((int)j[0], 0, 8),
                SecondBone = Math.Clamp((int)j[1], 0, 8),
                EndBone = Math.Clamp((int)j[2], 0, 8),
                RotationAxis = new Vector3(j[3], j[4], j[5]),
            };
        }
        else if(entry.Ccd is { Length: 2 } c)
        {
            ik.SolverOptions = new BoneIKInfo.CCDOptions { Depth = Math.Clamp(c[0], 1, 20), Iterations = Math.Clamp(c[1], 1, 20) };
        }
        else
        {
            ik.Enabled = false;
        }
        return ik;
    }

    private static float[] Pack(Transform t) =>
        [t.Position.X, t.Position.Y, t.Position.Z, t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W, t.Scale.X, t.Scale.Y, t.Scale.Z];

    private static Transform Unpack(float[] v) => v.Length < 10
        ? Transform.Identity
        : new Transform
        {
            Position = new Vector3(v[0], v[1], v[2]),
            Rotation = new Quaternion(v[3], v[4], v[5], v[6]),
            Scale = new Vector3(v[7], v[8], v[9]),
        };
}

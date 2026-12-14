using Brio.Capabilities.Actor;
using Brio.Core;
using Brio.Entities.Actor;
using Brio.Files;
using Brio.Game.Actor.Appearance;
using Brio.Game.Actor.Extensions;
using Brio.Game.Posing;
using Brio.Game.Posing.Skeletons;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Brio.Capabilities.Posing;

public class SkeletonPosingCapability : ActorCharacterCapability
{
    private readonly SkeletonService _skeletonService;
    private readonly PosingService _posingService;
    private readonly AnchorService _anchorService;


    public Skeleton? CharacterSkeleton { get; private set; }
    public Skeleton? MainHandSkeleton { get; private set; }
    public Skeleton? OffHandSkeleton { get; private set; }
    public Skeleton? PropSkeleton { get; private set; }
    public Skeleton? OrnamentSkeleton { get; private set; }

    public bool CharacterHasTail { get; private set; }
    public bool CharacterIsIVCS { get; private set; }
    public bool CharacterIsDawntrail { get; private set; }

    public IReadOnlyList<(Skeleton Skeleton, PoseInfoSlot Slot)> Skeletons => [.. new[] { (CharacterSkeleton, PoseInfoSlot.Character), (MainHandSkeleton, PoseInfoSlot.MainHand), (OffHandSkeleton, PoseInfoSlot.OffHand), (PropSkeleton, PoseInfoSlot.Prop), (OrnamentSkeleton, PoseInfoSlot.Ornament) }.Where(s => s.Item1 != null).Cast<(Skeleton Skeleton, PoseInfoSlot Slot)>()];

    public bool HasTransitiveActions => _transitiveActions.Count > 0;

    public PoseInfo PoseInfo { get; set; } = new PoseInfo();

    private readonly List<Action<Bone, BonePoseInfo>> _transitiveActions = [];


    public SkeletonPosingCapability(ActorEntity parent, SkeletonService skeletonService, PosingService posingService, AnchorService anchorService) : base(parent)
    {
        _skeletonService = skeletonService;
        _posingService = posingService;
        _anchorService = anchorService;

        _skeletonService.SkeletonUpdateStart += OnSkeletonUpdateStart;
        _skeletonService.SkeletonUpdateEnd += OnSkeletonUpdateEnd;
    }

    public void ResetPose()
    {
        PoseInfo.Clear();
    }

    public void RegisterTransitiveAction(Action<Bone, BonePoseInfo> action)
    {
        _transitiveActions.Add(action);
    }

    public void ExecuteTransitiveActions(Bone bone, BonePoseInfo poseInfo)
    {
        _transitiveActions.ForEach(a => a(bone, poseInfo));
    }

    public void ImportSkeletonPose(PoseData poseFile, PoseImporterOptions options, bool expressionPhase = false)
    {
        var importer = new PoseImporter(poseFile, options, expressionPhase);
        RegisterTransitiveAction(importer.ApplyBone);
    }

    public void ExportSkeletonPose(PoseData poseFile)
    {
        var skeleton = CharacterSkeleton;
        if(skeleton != null)
        {
            foreach(var bone in CharacterSkeleton!.Bones)
            {
                if(bone.IsPartialRoot && !bone.IsSkeletonRoot)
                    continue;

                poseFile.Bones[bone.Name] = bone.LastRawTransform;
            }
        }

        var mainHandSkeleton = MainHandSkeleton;
        if(mainHandSkeleton != null)
        {
            foreach(var bone in mainHandSkeleton!.Bones)
            {
                if(bone.IsPartialRoot && !bone.IsSkeletonRoot)
                    continue;

                poseFile.MainHand[bone.Name] = bone.LastRawTransform;
            }
        }

        var offHandSkeleton = OffHandSkeleton;
        if(offHandSkeleton != null)
        {
            foreach(var bone in offHandSkeleton!.Bones)
            {
                if(bone.IsPartialRoot && !bone.IsSkeletonRoot)
                    continue;

                poseFile.OffHand[bone.Name] = bone.LastRawTransform;
            }
        }

        var propSkeleton = PropSkeleton;
        if(propSkeleton != null)
        {
            foreach(var bone in propSkeleton!.Bones)
            {
                if(bone.IsPartialRoot && !bone.IsSkeletonRoot)
                    continue;

                poseFile.Prop[bone.Name] = bone.LastRawTransform;
            }
        }

        var ornamentSkeleton = OrnamentSkeleton;
        if(ornamentSkeleton != null)
        {
            foreach(var bone in ornamentSkeleton!.Bones)
            {
                if(bone.IsPartialRoot && !bone.IsSkeletonRoot)
                    continue;

                poseFile.Ornament[bone.Name] = bone.LastRawTransform;
            }
        }
    }

    // From LivePose (Thank You Caraxi!) https://github.com/Caraxi/LivePose/blob/69afd7ba4f46611ac6055266f2524d1ac1d22454/LivePose/UI/Windows/Specialized/PosingOverlayToolbarWindow.cs#L337
    public void ResetIK()
    {
        var pose = new PoseFile();
        ExportSkeletonPose(pose);
        foreach(var p in pose.Bones.Keys)
        {
            var bBone = GetBone(p, PoseInfoSlot.Character);
            if(bBone == null) continue;
            var bonePoseInfo = GetBonePose(bBone);

            bonePoseInfo.ClearStacks();
            bonePoseInfo.DefaultIK = BoneIKInfo.CalculateDefault(p);
        }

        ResetPose();
        ImportSkeletonPose(pose, new PoseImporterOptions(new BoneFilter(_posingService), TransformComponents.All, false));
    }

    public unsafe BonePoseInfo GetBonePose(BonePoseInfoId bone)
    {
        return PoseInfo.GetPoseInfo(bone);
    }

    public unsafe BonePoseInfo GetBonePose(Bone bone)
    {
        if(CharacterSkeleton != null && CharacterSkeleton == bone.Skeleton)
        {
            return PoseInfo.GetPoseInfo(bone, PoseInfoSlot.Character);
        }

        if(MainHandSkeleton != null && MainHandSkeleton == bone.Skeleton)
        {
            return PoseInfo.GetPoseInfo(bone, PoseInfoSlot.MainHand);
        }

        if(OffHandSkeleton != null && OffHandSkeleton == bone.Skeleton)
        {
            return PoseInfo.GetPoseInfo(bone, PoseInfoSlot.OffHand);
        }

        if(PropSkeleton != null && PropSkeleton == bone.Skeleton)
        {
            return PoseInfo.GetPoseInfo(bone, PoseInfoSlot.Prop);
        }

        if(OrnamentSkeleton != null && OrnamentSkeleton == bone.Skeleton)
        {
            return PoseInfo.GetPoseInfo(bone, PoseInfoSlot.Ornament);
        }

        return PoseInfo.GetPoseInfo(bone, PoseInfoSlot.Unknown);
    }

    public Bone? GetBone(BonePoseInfoId? id)
    {
        if(id == null)
            return null;

        return id.Value.Slot switch
        {
            PoseInfoSlot.Character => CharacterSkeleton?.Partials.ElementAtOrDefault(id.Value.Partial)?.GetBone(id.Value.BoneName),
            PoseInfoSlot.MainHand => MainHandSkeleton?.Partials.ElementAtOrDefault(id.Value.Partial)?.GetBone(id.Value.BoneName),
            PoseInfoSlot.OffHand => OffHandSkeleton?.Partials.ElementAtOrDefault(id.Value.Partial)?.GetBone(id.Value.BoneName),
            PoseInfoSlot.Prop => PropSkeleton?.Partials.ElementAtOrDefault(id.Value.Partial)?.GetBone(id.Value.BoneName),
            PoseInfoSlot.Ornament => OrnamentSkeleton?.Partials.ElementAtOrDefault(id.Value.Partial)?.GetBone(id.Value.BoneName),
            _ => null,
        };
    }

    public Bone? GetBone(string name, PoseInfoSlot slot)
    {
        return slot switch
        {
            PoseInfoSlot.Character => CharacterSkeleton?.GetFirstVisibleBone(name),
            PoseInfoSlot.MainHand => MainHandSkeleton?.GetFirstVisibleBone(name),
            PoseInfoSlot.OffHand => OffHandSkeleton?.GetFirstVisibleBone(name),
            PoseInfoSlot.Prop => PropSkeleton?.GetFirstVisibleBone(name),
            PoseInfoSlot.Ornament => OrnamentSkeleton?.GetFirstVisibleBone(name),
            _ => null,
        };
    }

    private unsafe void UpdateCache()
    {
        MainHandSkeleton = _skeletonService.GetSkeleton(Character.GetWeaponCharacterBase(ActorEquipSlot.MainHand));
        OffHandSkeleton = _skeletonService.GetSkeleton(Character.GetWeaponCharacterBase(ActorEquipSlot.OffHand));
        PropSkeleton = _skeletonService.GetSkeleton(Character.GetWeaponCharacterBase(ActorEquipSlot.Prop));
        OrnamentSkeleton = _skeletonService.GetSkeleton(Character.GetOrnamentBase());

        var newCharacterSkeleton = _skeletonService.GetSkeleton(Character.GetCharacterBase());
        if(newCharacterSkeleton != CharacterSkeleton)
        {
            CharacterSkeleton = newCharacterSkeleton;
            CharacterHasTail = CharacterSkeleton?.GetFirstVisibleBone("n_sippo_a") != null;
            CharacterIsIVCS = CharacterSkeleton?.GetFirstVisibleBone("iv_ko_c_l") != null;
            CharacterIsDawntrail = CharacterSkeleton?.GetFirstVisibleBone("j_f_bero_01") != null;
        }

        _skeletonService.RegisterForFrameUpdate(CharacterSkeleton, this);
        _skeletonService.RegisterForFrameUpdate(MainHandSkeleton, this);
        _skeletonService.RegisterForFrameUpdate(OffHandSkeleton, this);
        _skeletonService.RegisterForFrameUpdate(PropSkeleton, this);
        _skeletonService.RegisterForFrameUpdate(OrnamentSkeleton, this);
    }

    public bool FilterFaceBones(BonePoseInfoId obj)
    {
        var skeleton = obj.Slot switch
        {
            PoseInfoSlot.Character => CharacterSkeleton,
            _ => null
        };

        var bone = skeleton?.GetFirstVisibleBone(obj.BoneName);
        if(bone == null) return false;

        return bone.IsFaceBone;
    }

    public bool FilterNonFaceBones(BonePoseInfoId obj) => !FilterFaceBones(obj);

    private void OnSkeletonUpdateStart()
    {
        UpdateCache();
        RegisterFollowActions();
    }

    private readonly Dictionary<string, LocalBone> _lastLocal = [];
    private Dictionary<string, LocalBone>? _blendFrom;
    private float _blendWeight;

    private readonly record struct LocalBone(Vector3 Position, Quaternion Rotation, Vector3 Scale);

    public float PoseBlendWeight => _blendFrom == null ? 0 : _blendWeight;
    public int PoseBlendMatchedBones { get; private set; }

    public void BeginPoseBlend()
    {
        _blendFrom = new Dictionary<string, LocalBone>(_lastLocal);
        _blendWeight = 1;
    }

    public void SetPoseBlendWeight(float weight)
    {
        _blendWeight = weight;
        if(weight <= 0)
            _blendFrom = null;
    }

    private static readonly string[] PhysicsPrefixes = ["j_kami", "j_ex_", "j_mune", "j_sk_"];

    public void BlendAnimationPose(Skeleton skeleton)
    {
        PoseBlendMatchedBones = 0;
        if(skeleton != CharacterSkeleton)
            return;

        _lastLocal.Clear();
        for(var p = 0; p < skeleton.Partials.Count; p++)
            BlendPartial(skeleton.Partials[p], p);
    }

    // Works from the model pose, which already holds the physics result.
    private unsafe void BlendPartial(PartialSkeleton partial, int partialIndex)
    {
        var pose = partial.GetBestPose();
        if(pose == null || pose->Skeleton == null || pose->LocalPose.Data == null || pose->ModelPose.Data == null)
            return;

        var count = Math.Min(pose->Skeleton->Bones.Length, Math.Min(pose->LocalPose.Length, pose->ModelPose.Length));
        var from = _blendWeight > 0 ? _blendFrom : null;
        var weight = _blendWeight;
        var oldModels = new LocalBone[count];
        var newModels = from != null ? new LocalBone[count] : null;

        for(var i = 0; i < count; i++)
        {
            var boneName = partial.GetBone(i)?.Name;
            var name = boneName == null || PhysicsPrefixes.Any(boneName.StartsWith) ? null : $"{partialIndex}/{boneName}";
            var parentIndex = pose->Skeleton->ParentIndices[i];
            var hasParent = parentIndex >= 0 && parentIndex < i;

            Transform model = pose->AccessBoneModelSpace(i, FFXIVClientStructs.Havok.Animation.Rig.hkaPose.PropagateOrNot.DontPropagate);
            oldModels[i] = new LocalBone(model.Position, model.Rotation, model.Scale);
            var current = hasParent ? Relative(oldModels[parentIndex], oldModels[i]) : oldModels[i];
            if(name != null)
                _lastLocal.TryAdd(name, current);

            if(newModels == null)
                continue;

            var blended = current;
            if(name != null && from!.TryGetValue(name, out var target))
            {
                blended = new LocalBone(
                    Vector3.Lerp(current.Position, target.Position, weight),
                    Quaternion.Normalize(Quaternion.Slerp(current.Rotation, target.Rotation, weight)),
                    Vector3.Lerp(current.Scale, target.Scale, weight));
                PoseBlendMatchedBones++;
            }

            newModels[i] = hasParent ? Compose(newModels[parentIndex], blended) : blended;
            Write(pose->LocalPose.Data + i, blended);
            Write(pose->ModelPose.Data + i, newModels[i]);
        }
    }

    private static LocalBone Relative(LocalBone parent, LocalBone child)
    {
        var inverse = Quaternion.Conjugate(parent.Rotation);
        return new LocalBone(
            Divide(Vector3.Transform(child.Position - parent.Position, inverse), parent.Scale),
            Quaternion.Normalize(inverse * child.Rotation),
            Divide(child.Scale, parent.Scale));
    }

    private static LocalBone Compose(LocalBone parent, LocalBone local) => new(
        parent.Position + Vector3.Transform(parent.Scale * local.Position, parent.Rotation),
        Quaternion.Normalize(parent.Rotation * local.Rotation),
        parent.Scale * local.Scale);

    private static Vector3 Divide(Vector3 value, Vector3 by) => new(
        by.X != 0 ? value.X / by.X : value.X,
        by.Y != 0 ? value.Y / by.Y : value.Y,
        by.Z != 0 ? value.Z / by.Z : value.Z);

    private static unsafe void Write(FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf* target, LocalBone value)
    {
        target->Translation.X = value.Position.X;
        target->Translation.Y = value.Position.Y;
        target->Translation.Z = value.Position.Z;
        target->Rotation.X = value.Rotation.X;
        target->Rotation.Y = value.Rotation.Y;
        target->Rotation.Z = value.Rotation.Z;
        target->Rotation.W = value.Rotation.W;
        target->Scale.X = value.Scale.X;
        target->Scale.Y = value.Scale.Y;
        target->Scale.Z = value.Scale.Z;
    }

    private void OnSkeletonUpdateEnd()
    {
        _transitiveActions.Clear();

        foreach(var pose in PoseInfo.AllPoses)
            pose.RemoveTransientStacks();
    }

    private void RegisterFollowActions()
    {
        foreach(var pose in PoseInfo.AllPoses)
        {
            var follow = pose.Follow;
            if(follow is null || !follow.Enabled || !follow.HasValidAnchor)
                continue;

            var anchor = _anchorService.Get(follow.AnchorId);
            if(anchor is null)
                continue;

            RegisterTransitiveAction((bone, bonePoseInfo) =>
            {
                if(bonePoseInfo != pose)
                    return;
                ApplyFollowToBone(bone, bonePoseInfo, follow, anchor);
            });
        }
    }

    private unsafe void ApplyFollowToBone(Bone bone, BonePoseInfo bonePoseInfo, BoneFollowInfo follow, PoseAnchor anchor)
    {
        if(bone.Skeleton.CharacterBase is null)
            return;

        if(!_anchorService.TryGetWorldTransform(anchor, out var anchorWorld))
            return;

        if(_anchorService.TryGetSourceBone(anchor, out var sourceBone) && sourceBone == bone)
            return;

        var dstActorWorld = AnchorService.GetActorWorldTransform(bone.Skeleton.CharacterBase);
        var invDstRot = Quaternion.Conjugate(dstActorWorld.Rotation);
        var dstActorScaleRcp = SafeRcp(dstActorWorld.Scale);

        var targetModelPos = Vector3.Transform(anchorWorld.Position - dstActorWorld.Position, invDstRot) * dstActorScaleRcp;
        var targetModelRot = invDstRot * anchorWorld.Rotation;

        var current = bone.LastTransform;
        var stackTransform = Transform.Identity;

        if(follow.FollowPosition)
            stackTransform.Position = targetModelPos - current.Position;

        if(follow.FollowRotation)
            stackTransform.Rotation = Quaternion.Normalize(Quaternion.Conjugate(current.Rotation) * targetModelRot);

        if(follow.FollowScale)
            stackTransform.Scale = anchorWorld.Scale - current.Scale;

        if(stackTransform.IsPositionNaN() || stackTransform.IsRotationNaN() || stackTransform.IsScaleNaN())
            return;

        var ik = bonePoseInfo.DefaultIK.Enabled && follow.FollowPosition
            ? bonePoseInfo.DefaultIK
            : BoneIKInfo.Disabled;

        bonePoseInfo.AddTransientStack(new BonePoseTransformInfo(TransformComponents.None, ik, stackTransform));
    }

    private static Vector3 SafeRcp(Vector3 v)
    {
        return new Vector3(
            MathF.Abs(v.X) > 1e-6f ? 1f / v.X : 0f,
            MathF.Abs(v.Y) > 1e-6f ? 1f / v.Y : 0f,
            MathF.Abs(v.Z) > 1e-6f ? 1f / v.Z : 0f
        );
    }

    public override void Dispose()
    {
        _skeletonService.SkeletonUpdateStart -= OnSkeletonUpdateStart;
        _skeletonService.SkeletonUpdateEnd -= OnSkeletonUpdateEnd;

        _transitiveActions.Clear();

        PoseInfo.Clear();
        base.Dispose();
    }
}

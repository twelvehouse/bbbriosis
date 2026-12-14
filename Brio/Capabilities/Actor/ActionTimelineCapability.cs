using Brio.Config;
using Brio.Entities;
using Brio.Entities.Actor;
using Brio.Game.Actor.Extensions;
using Brio.Game.Posing;
using Brio.Game.Types;
using Brio.UI.Widgets.Actor;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using static Brio.Game.Actor.ActionTimelineService;

namespace Brio.Capabilities.Actor;

public class ActionTimelineCapability : ActorCharacterCapability
{
    private readonly IFramework _framework;

    public unsafe float SpeedMultiplier => SpeedMultiplierOverride ?? Character.Native()->Timeline.OverallSpeed;
    public bool HasSpeedMultiplierOverride => SpeedMultiplierOverride.HasValue;
    public float? SpeedMultiplierOverride
    {
        get;
        private set
        {
            field = value;
            UpdateBodyFreeze();
        }
    }
    public float? ChosenSpeed { get; private set; }
    public bool IsFrozen => SpeedMultiplierOverride == 0;

    public float? AppliedOverallSpeed => IsFrozen ? 1 : SpeedMultiplierOverride;

    private static readonly ActionTimelineSlots[] BodySlots =
        Enum.GetValues<ActionTimelineSlots>().Where(s => s is not (ActionTimelineSlots.Facial or ActionTimelineSlots.Lips)).ToArray();
    private bool _bodyFrozen;

    private unsafe void UpdateBodyFreeze()
    {
        if(IsFrozen == _bodyFrozen)
            return;

        _bodyFrozen = IsFrozen;
        if(Character.Native() == null)
            return;

        foreach(var slot in BodySlots)
        {
            if(_bodyFrozen)
            {
                SetSlotSpeedOverride(slot, 0);
            }
            else
            {
                ResetSlotSpeedOverride(slot);
                Character.Native()->Timeline.TimelineSequencer.SetSlotSpeed((uint)slot, 1);
            }
        }
    }
    public bool IsPaused { get; private set; } = false;

    public bool HasOverride => (SlotedBlendAnimation != 0 || SlotedBaseAnimation != 0) && (HasBaseOverride || HasSpeedMultiplierOverride || DoBaseInterrupt is false || LipsOverride > 0);

    public bool DoBaseInterrupt = true;
    public int SlotedBaseAnimation = 0;
    public int SlotedBlendAnimation = 0;

    public unsafe ushort LipsOverride
    {
        get => Character.Native()->Timeline.LipsOverride;
        set => Character.Native()->Timeline.SetLipsOverrideTimeline(value);
    }

    private readonly Dictionary<ActionTimelineSlots, float> _actionTimelineSlotSpeedOverrides = [];
    private OriginalBaseAnimation? _originalBaseAnimation = null;
    private bool _slotsDirty = false;

    private readonly EntityManager _entityManager;
    private bool _syncSpeed;

    public ActionTimelineCapability(IFramework framework, ActorEntity parent, EntityManager entityManager, PhysicsService physicsService, ConfigurationService configService) : base(parent)
    {
        _framework = framework;
        _entityManager = entityManager;
        _framework.Update += OnFrameworkUpdate;

        Widget = new ActionTimelineWidget(this, entityManager, physicsService, configService);
    }

    public bool SyncSpeed
    {
        get => _syncSpeed;
        set
        {
            if(value == _syncSpeed)
                return;

            _syncSpeed = value;
            if(value && SyncedPeers().FirstOrDefault() is { } peer)
                MatchSpeed(peer);
        }
    }

    public ushort HeldExpression { get; private set; }

    public void HoldExpression(ushort expression)
    {
        HeldExpression = expression;
        SlotedBlendAnimation = expression;
        BlendTimeline(expression);
    }

    public void ReleaseExpression() => HeldExpression = 0;

    private unsafe void OnFrameworkUpdate(IFramework framework)
    {
        if(HeldExpression == 0)
            return;

        var chara = Character.Native();
        if(chara == null)
            return;

        if(chara->Timeline.TimelineSequencer.TimelineIds[(int)ActionTimelineSlots.Facial] != HeldExpression)
            BlendTimeline(HeldExpression);
    }

    public unsafe void SetOverallSpeedOverride(float speed)
    {
        if(speed != 0)
            ChosenSpeed = speed;

        SpeedMultiplierOverride = speed;
        Character.Native()->Timeline.OverallSpeed = AppliedOverallSpeed ?? speed;
        ShareSpeed();
    }

    public void ResetOverallSpeedOverride()
    {
        SpeedMultiplierOverride = null;
        ChosenSpeed = null;
        ShareSpeed();
    }

    public void ResumeChosenSpeed()
    {
        if(ChosenSpeed is { } speed)
        {
            SetOverallSpeedOverride(speed);
            return;
        }

        SpeedMultiplierOverride = null;
        ShareSpeed();
    }

    public unsafe void HoldPose()
    {
        SpeedMultiplierOverride = 0;
        Character.Native()->Timeline.OverallSpeed = 1;
    }

    private void ShareSpeed()
    {
        foreach(var peer in SyncedPeers())
            peer.MatchSpeed(this);
    }

    private IEnumerable<ActionTimelineCapability> SyncedPeers()
    {
        if(!_syncSpeed)
            yield break;

        foreach(var actor in _entityManager.TryGetAllActors())
        {
            if(actor.TryGetCapability<ActionTimelineCapability>(out var peer) && peer != this && peer._syncSpeed)
                yield return peer;
        }
    }

    private unsafe void MatchSpeed(ActionTimelineCapability source)
    {
        ChosenSpeed = source.ChosenSpeed;
        SpeedMultiplierOverride = source.SpeedMultiplierOverride;
        if(AppliedOverallSpeed is { } speed)
            Character.Native()->Timeline.OverallSpeed = speed;
    }

    public unsafe ActionTimelineUnion GetSlotAction(ActionTimelineSlots slot)
    {
        var timeline = Character.Native()->Timeline.TimelineSequencer.TimelineIds[(int)slot];
        return new ActionTimelineId(timeline);
    }

    public unsafe float GetSlotSpeed(ActionTimelineSlots slot)
    {
        if(_actionTimelineSlotSpeedOverrides.TryGetValue(slot, out float speed))
            return speed;

        return Character.Native()->Timeline.TimelineSequencer.TimelineSpeeds[(int)slot];
    }

    public unsafe void SetSlotSpeedOverride(ActionTimelineSlots slot, float speed)
    {
        _actionTimelineSlotSpeedOverrides[slot] = speed;
        Character.Native()->Timeline.TimelineSequencer.SetSlotSpeed((uint)slot, speed);
        _slotsDirty = true;
    }

    public bool HasSlotSpeedOverride(ActionTimelineSlots slot)
    {
        return _actionTimelineSlotSpeedOverrides.ContainsKey(slot);
    }

    public void ResetSlotSpeedOverride(ActionTimelineSlots slot)
    {
        _actionTimelineSlotSpeedOverrides.Remove(slot);
        _slotsDirty = true;
    }

    public bool CheckAndResetDirtySlots() => _slotsDirty && !(_slotsDirty = false);

    public unsafe void ApplyBaseOverride(ushort actionTimeline, bool interrupt)
    {
        if(_originalBaseAnimation == null)
            _originalBaseAnimation = new(Character.Native()->Mode, Character.Native()->ModeParam, Character.Native()->Timeline.BaseOverride);

        var chara = Character.Native();

        // Setting the mode again on every switch resets cloth and hair physics.
        if(chara->Mode != CharacterModes.AnimLock)
            chara->SetMode(CharacterModes.AnimLock, 0);
        chara->Timeline.BaseOverride = actionTimeline;

        if(interrupt)
            BlendTimeline(actionTimeline);
    }

    public async void StopSpeedAndResetTimeline(Action? postStopAction = null, bool resetSpeedAfterAction = false)
    {
        Brio.Log.Verbose($"StopSpeedAndResetTimeline {postStopAction is not null} {resetSpeedAfterAction}");

        var oldSpeed = SpeedMultiplier;

        SetOverallSpeedOverride(0);

        Brio.Log.Verbose($"SetOverallSpeedOverride {oldSpeed} {SpeedMultiplier}");

        await _framework.RunOnTick(() =>
        {
            unsafe
            {
                var drawObj = Character.Native()->GameObject.DrawObject;
                if(drawObj == null)
                    return;

                if(drawObj->Object.GetObjectType() != ObjectType.CharacterBase)
                    return;

                var charaBase = (CharacterBase*)drawObj;
                if(charaBase->Skeleton == null)
                    return;

                var skeleton = charaBase->Skeleton;
                for(int p = 0; p < skeleton->PartialSkeletonCount; ++p)
                {
                    var partial = &skeleton->PartialSkeletons[p];

                    var animatedSkele = partial->GetHavokAnimatedSkeleton(0);
                    if(animatedSkele == null)
                        continue;

                    for(int c = 0; c < animatedSkele->AnimationControls.Length; ++c)
                    {
                        var control = animatedSkele->AnimationControls[c].Value;
                        if(control == null)
                            continue;

                        var binding = control->hkaAnimationControl.Binding;
                        if(binding.ptr == null)
                            continue;

                        var anim = binding.ptr->Animation.ptr;
                        if(anim == null)
                            continue;

                        if(control->PlaybackSpeed == 0)
                        {
                            control->hkaAnimationControl.LocalTime = 0;
                        }
                    }
                }
            }
        }, delayTicks: 4);

        postStopAction?.Invoke();

        if(resetSpeedAfterAction)
        {
            await _framework.RunOnTick(() =>
            {
                SetOverallSpeedOverride(oldSpeed);
            }, delayTicks: 2);
        }
    }

    public unsafe void ResetBaseOverride()
    {
        if(_originalBaseAnimation == null)
            return;

        var chara = Character.Native();

        chara->Timeline.BaseOverride = _originalBaseAnimation.Value.OriginalTimeline;
        chara->Mode = _originalBaseAnimation.Value.OriginalMode;
        chara->ModeParam = _originalBaseAnimation.Value.OriginalInput;

        _originalBaseAnimation = null;

        BlendTimeline(3);
    }

    public bool HasBaseOverride => _originalBaseAnimation != null;

    public unsafe void BlendTimeline(ushort actionTimeline)
    {
        Character.Native()->Timeline.TimelineSequencer.PlayTimeline(actionTimeline);
    }

    public void Stop()
    {
        if(HasBaseOverride)
        {
            ResetBaseOverride();
            SpeedMultiplierOverride = null;
        }
    }

    public void Reset()
    {
        DoBaseInterrupt = true;

        SlotedBaseAnimation = 0;
        SlotedBlendAnimation = 0;
        LipsOverride = 0;

        IsPaused = false;

        ResetBaseOverride();
        ResetOverallSpeedOverride();
    }

    public override void Dispose()
    {
        _framework.Update -= OnFrameworkUpdate;
        HeldExpression = 0;
        SpeedMultiplierOverride = null;
        _actionTimelineSlotSpeedOverrides.Clear();
        ResetBaseOverride();

        base.Dispose();
    }

    public static ActionTimelineCapability? CreateIfEligible(IServiceProvider provider, ActorEntity entity)
    {
        if(entity.GameObject is ICharacter)
            return ActivatorUtilities.CreateInstance<ActionTimelineCapability>(provider, entity);

        return null;
    }

    public record struct OriginalBaseAnimation(CharacterModes OriginalMode, byte OriginalInput, ushort OriginalTimeline);
}

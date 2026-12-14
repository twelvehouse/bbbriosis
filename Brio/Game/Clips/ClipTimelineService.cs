using Brio.Capabilities.Actor;
using Brio.Capabilities.Posing;
using Brio.Core;
using Brio.Entities;
using Brio.Entities.Actor;
using Brio.Game.Camera;
using Brio.Game.GPose;
using Brio.Game.Posing;
using Brio.Game.Stage;
using Brio.Services;
using Brio.Services.MediatorMessages;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Brio.Game.Clips;

public class ClipTimelineService : MediatorSubscriberBase
{
    // While paused, a newly switched animation runs until the game's own crossfade (about 0.65 s)
    // drops the previous animation; a crossfade frozen at speed 0 leaves it mixed in.
    private const double SettleTimeout = 1.5;
    // The new animation's control appears a few frames after the switch.
    private const double ControlAppears = 0.1;
    private const ushort StraightFace = 604;
    private const ushort NeutralFace = 3;

    private readonly IObjectTable _objectTable;
    private readonly GPoseService _gPoseService;
    private readonly EntityManager _entityManager;
    private readonly HistoryService _historyService;
    private readonly VirtualCameraManager _cameraManager;
    private readonly Dictionary<ClipTrack, TrackState> _states = [];
    private bool _dirty;
    private bool _wrapped;

    public ClipTimeline Timeline { get; private set; } = new();
    public double CurrentTime { get; private set; }
    public bool IsPlaying { get; private set; }
    public AnimationClip? SelectedClip { get; set; }
    public ClipTrace Trace { get; }

    public ClipTimelineService(Mediator mediator, GPoseService gPoseService, EntityManager entityManager, HistoryService historyService, VirtualCameraManager cameraManager, IDalamudPluginInterface pluginInterface, IObjectTable objectTable) : base(mediator)
    {
        _objectTable = objectTable;
        _gPoseService = gPoseService;
        _entityManager = entityManager;
        _historyService = historyService;
        _cameraManager = cameraManager;
        Trace = new ClipTrace(System.IO.Path.Combine(pluginInterface.GetPluginConfigDirectory(), "Data", "Trace"));

        mediator.Subscribe<FrameworkUpdateMessage>(this, msg => OnFrameworkUpdate(msg.Framework));
        mediator.Subscribe<GposeStateChangedMessage>(this, change =>
        {
            // GPose actors are gone once GPose ends, so the timeline that drove them goes too.
            if(!change.NewState)
                SetTimeline(new ClipTimeline());
        });
    }

    private Vector3 Origin => _objectTable.LocalPlayer?.Position ?? Vector3.Zero;

    public string SaveJson()
    {
        CaptureActiveLooks();
        return Timeline.ToJson(Origin);
    }

    public bool LoadJson(string json)
    {
        if(ClipTimeline.FromJson(json, Origin) is not { } timeline)
            return false;
        SetTimeline(timeline);
        return true;
    }

    public bool SceneLoading { get; set; }

    public void SetTimeline(ClipTimeline timeline)
    {
        IsPlaying = false;
        _states.Clear();
        Timeline = timeline;
        SelectedClip = null;
        CurrentTime = 0;
        _dirty = true;
    }

    public void Play() => IsPlaying = true;

    public void Pause()
    {
        IsPlaying = false;
        _dirty = true;
    }

    public void Stop()
    {
        IsPlaying = false;
        Seek(0);
    }

    public void Seek(double time)
    {
        CurrentTime = Math.Clamp(time, 0, LastFrame);
        _dirty = true;
    }

    public void MarkDirty() => _dirty = true;

    private double LastFrame => Math.Max(0, Timeline.Length - 0.0001);

    public ActorEntity? ActorFor(ClipTrack track) =>
        _entityManager.TryGetAllActors().FirstOrDefault(a => a.FriendlyName == track.ActorName);

    public IEnumerable<ActorEntity> Actors() => _entityManager.TryGetAllActors();

    public VirtualCamera? FreeCamera => _cameraManager.CurrentCamera is { IsFreeCamera: true } camera ? camera : null;

    public static CameraPose ReadCamera(VirtualCamera camera) =>
        new(camera.Position, camera.Rotation, camera.PivotRotation, camera.FoV, camera.Pan);

    public float OwnLookHighlight()
    {
        if(!_gPoseService.IsGPosing)
            return 0;

        var highlight = 0f;
        foreach(var track in Timeline.Tracks)
        {
            if(track.At(CurrentTime) is { OwnLook: true } clip)
                highlight = Math.Max(highlight, clip == SelectedClip ? 1f : 1f / 3);
        }
        return highlight;
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if(!_gPoseService.IsGPosing || Timeline.IsEmpty)
            return;

        var delta = framework.UpdateDelta.TotalSeconds;
        if(IsPlaying)
        {
            CurrentTime += delta;
            if(CurrentTime >= Timeline.Length)
            {
                if(Timeline.Loop && Timeline.Length > 0)
                {
                    CurrentTime %= Timeline.Length;
                    _wrapped = true;
                }
                else
                {
                    CurrentTime = LastFrame;
                    IsPlaying = false;
                }
            }
        }

        if(_states.Count > Timeline.Tracks.Count)
        {
            foreach(var removed in _states.Keys.Where(t => !Timeline.Tracks.Contains(t)).ToList())
                _states.Remove(removed);
        }

        var applyMotion = IsPlaying || _dirty;
        _dirty = false;
        foreach(var track in Timeline.Tracks)
        {
            if(ActorFor(track) is not { } actor || !actor.TryGetCapability<ActionTimelineCapability>(out var timeline))
                continue;

            if(SceneLoading || actor.IsLoading)
            {
                _states.Remove(track);
                _dirty = true;
                continue;
            }

            if(!_states.TryGetValue(track, out var state) || state.Actor != actor)
                _states[track] = state = new TrackState { Actor = actor };

            var clip = track.At(CurrentTime);
            if(applyMotion)
                ApplyMotion(actor, timeline, state, clip, delta);
            ApplyLook(actor, timeline, track, state, clip);
            if(Trace.IsRecording)
                Trace.Record(delta, CurrentTime, IsPlaying, actor, timeline, clip, state.SinceSwitch);
        }
        Trace.EndFrame();

        if(applyMotion && Timeline.Camera is { } cameraTrack && FreeCamera is { } camera
            && CameraMath.Evaluate(cameraTrack, CurrentTime) is { } pose)
        {
            camera.Position = pose.Position;
            camera.Rotation = pose.Rotation;
            camera.PivotRotation = pose.Roll;
            camera.FoV = pose.FoV;
            camera.Pan = pose.Pan;
        }
        _wrapped = false;
    }

    private void ApplyMotion(ActorEntity actor, ActionTimelineCapability timeline, TrackState state, AnimationClip? clip, double delta)
    {
        var skeleton = actor.TryGetCapability<SkeletonPosingCapability>(out var posing) ? posing : null;
        if(clip != state.Clip || _wrapped)
        {
            if(IsPlaying && clip is { BlendIn: > 0 } && (state.Clip != null || _wrapped))
            {
                skeleton?.BeginPoseBlend();
                state.Blending = true;
            }

            if(clip != state.Clip)
                Switch(timeline, state, clip);
            state.Clip = clip;
        }

        state.SinceSwitch += delta;

        if(state.Blending)
        {
            var weight = IsPlaying && clip != null ? 1 - Ease((CurrentTime - clip.Start) / clip.BlendIn) : 0;
            skeleton?.SetPoseBlendWeight(weight);
            state.Blending = weight > 0;
        }

        if(clip != null)
            DriveTime(timeline, state, clip, delta);
    }

    private static void Switch(ActionTimelineCapability timeline, TrackState state, AnimationClip? clip)
    {
        state.SinceSwitch = 0;
        state.SpeedFactor = float.NaN;
        state.Settling = false;
        state.HeldAtEnd = false;

        if(clip == null || clip.Animation == 0)
        {
            timeline.ResetBaseOverride();
            timeline.ResetOverallSpeedOverride();
            return;
        }

        timeline.SlotedBaseAnimation = clip.Animation;
        timeline.ApplyBaseOverride(clip.Animation, true);
    }

    private void DriveTime(ActionTimelineCapability timeline, TrackState state, AnimationClip clip, double delta)
    {
        if(clip.Animation == 0)
            return;

        var local = CurrentTime - clip.Start;
        var factor = PlaybackControl.SpeedFactor(clip.Playback, local);

        if(IsPlaying && factor >= 0 && !clip.LoopAnimation && (state.HeldAtEnd || (state.SinceSwitch >= ControlAppears && ReachesEnd(timeline, clip.Speed * factor * delta))))
        {
            // Stop on the last frame before the game wraps the motion back to its start.
            if(!state.HeldAtEnd && AnimationClock.TryRead(timeline.Character, out _, out var end))
            {
                timeline.HoldPose();
                AnimationClock.SetTime(timeline.Character, (float)(end - ClipMath.LastFrameMargin));
            }
            state.HeldAtEnd = true;
            state.SpeedFactor = float.NaN;
            return;
        }

        if(IsPlaying && factor >= 0)
        {
            if(factor != state.SpeedFactor)
                timeline.SetOverallSpeedOverride(clip.Speed * factor);
            state.SpeedFactor = factor;
            state.Settling = false;
            return;
        }

        state.SpeedFactor = float.NaN;
        if(state.SinceSwitch < SettleTimeout && (state.SinceSwitch < ControlAppears || AnimationClock.ControlCount(timeline.Character) > 1))
        {
            if(!state.Settling)
                timeline.SetOverallSpeedOverride(1);
            state.Settling = true;
            _dirty = true;
            return;
        }

        if(state.Settling || !timeline.IsFrozen)
            timeline.HoldPose();
        state.Settling = false;

        if(AnimationClock.TryRead(timeline.Character, out _, out var duration))
            AnimationClock.SetTime(timeline.Character, (float)ClipMath.AnimationTime(clip, CurrentTime, duration));
    }

    private static bool ReachesEnd(ActionTimelineCapability timeline, double step) =>
        AnimationClock.TryRead(timeline.Character, out var time, out var duration) && time + step * 1.5 >= duration;

    public void CaptureActiveLooks()
    {
        foreach(var (track, state) in _states)
        {
            if(state.Look != null && state.LookClip == null && ActorFor(track) is { } actor && actor == state.Actor
                && actor.TryGetCapability<ActionTimelineCapability>(out var timeline))
                Capture(state.Look, actor, timeline, state);
        }
    }

    private void ApplyLook(ActorEntity actor, ActionTimelineCapability timeline, ClipTrack track, TrackState state, AnimationClip? clip)
    {
        var look = track.LookAt(clip);

        if(look != state.Look)
        {
            if(state.Look != null && state.LookClip == null)
                Capture(state.Look, actor, timeline, state);

            state.LookClip = null;
            if(look.Pose == null)
            {
                state.FaceApplied = false;
                Capture(look, actor, timeline, state);
            }
            else
            {
                Enter(look, actor, timeline, state, IsPlaying && state.Look != null && clip is { BlendIn: > 0 } ? clip : null);
                _historyService.Forget(actor.Id);
            }
            state.Look = look;
            return;
        }

        if(state.LookClip == null && !state.FaceApplied && Face(actor) is { } pendingFace)
        {
            pendingFace.ApplyPresetControls(look.Facial);
            state.FaceApplied = true;
        }

        if(state.LookClip is not { } blendClip)
            return;

        var face = Face(actor);
        var model = actor.TryGetCapability<ModelPosingCapability>(out var m) ? m : null;
        var weight = IsPlaying && clip == blendClip ? Ease((CurrentTime - blendClip.Start) / blendClip.BlendIn) : 1;

        if(face != null && state.FaceFrom is { } from)
        {
            face.ApplyPresetControls(from.Keys.Union(look.Facial.Keys).ToDictionary(
                id => id,
                id => from.GetValueOrDefault(id) + (look.Facial.GetValueOrDefault(id) - from.GetValueOrDefault(id)) * weight));
        }

        if(state.PoseFrom != null && state.PoseTo != null && actor.TryGetCapability<SkeletonPosingCapability>(out var skeleton))
            skeleton.PoseInfo = weight >= 1 ? state.PoseTo : PoseSnapshotMapping.Mix(state.PoseFrom, state.PoseTo, weight);

        if(model != null && state.ModelFrom is { } a && look.Pose?.TryGetModel(out var b) == true)
        {
            model.Transform = new Transform
            {
                Position = Vector3.Lerp(a.Position, b.Position, weight),
                Rotation = Quaternion.Slerp(a.Rotation, b.Rotation, weight),
                Scale = Vector3.Lerp(a.Scale, b.Scale, weight),
            };
        }

        if(weight >= 1)
        {
            state.LookClip = null;
            state.FaceFrom = null;
            state.ModelFrom = null;
            state.PoseFrom = null;
            state.PoseTo = null;
        }
    }

    private static void Enter(RoleLook look, ActorEntity actor, ActionTimelineCapability timeline, TrackState state, AnimationClip? blendClip)
    {
        var face = Face(actor);
        state.LookClip = blendClip;
        state.FaceFrom = blendClip != null ? face?.CapturePresetControls().ToDictionary() : null;
        if(blendClip == null)
            face?.ApplyPresetControls(look.Facial);
        state.FaceApplied = face != null;

        ApplyExpression(timeline, look.Expression);
        if(timeline.LipsOverride != look.Lips)
            timeline.LipsOverride = look.Lips;
        if(actor.TryGetCapability<ActorDynamicPoseCapability>(out var lookAt))
            LookAtMapping.Apply(lookAt, look.LookAt);

        if(look.Pose is not { } pose)
            return;

        if(actor.TryGetCapability<SkeletonPosingCapability>(out var skeleton))
        {
            var target = pose.ToPoseInfo();
            state.PoseFrom = blendClip != null ? skeleton.PoseInfo : null;
            state.PoseTo = blendClip != null ? target : null;
            if(blendClip == null)
                skeleton.PoseInfo = target;
        }

        if(actor.TryGetCapability<ModelPosingCapability>(out var model) && pose.TryGetModel(out var transform))
        {
            if(blendClip != null)
                state.ModelFrom = model.Transform;
            else
                model.Transform = transform;
        }
    }

    private static FacialControlCapability? Face(ActorEntity actor) =>
        actor.TryGetCapability<FacialControlCapability>(out var face) && face.IsAvailable ? face : null;

    private static void Capture(RoleLook look, ActorEntity actor, ActionTimelineCapability timeline, TrackState state)
    {
        if(Face(actor) is { } face && (state.FaceApplied || look.Pose == null))
        {
            look.Facial = face.CapturePresetControls().ToDictionary();
            state.FaceApplied = true;
        }
        look.Expression = timeline.HeldExpression;
        look.Lips = timeline.LipsOverride;
        if(actor.TryGetCapability<ActorDynamicPoseCapability>(out var lookAt))
            look.LookAt = LookAtMapping.Capture(lookAt);
        if(actor.TryGetCapability<SkeletonPosingCapability>(out var skeleton) && actor.TryGetCapability<ModelPosingCapability>(out var model))
            look.Pose = PoseSnapshotMapping.Capture(skeleton.PoseInfo, model.Transform);
    }

    private static void ApplyExpression(ActionTimelineCapability timeline, ushort expression)
    {
        if(expression != 0)
        {
            if(timeline.HeldExpression != expression)
                timeline.HoldExpression(expression);
        }
        else if(timeline.HeldExpression != 0)
        {
            timeline.ReleaseExpression();
            timeline.BlendTimeline(StraightFace);
            timeline.BlendTimeline(NeutralFace);
        }
    }

    private static float Ease(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return (float)(x * x * (3 - 2 * x));
    }

    private sealed class TrackState
    {
        public ActorEntity? Actor;
        public AnimationClip? Clip;
        public double SinceSwitch;
        public float SpeedFactor = float.NaN;
        public bool Settling;
        public bool HeldAtEnd;
        public bool Blending;

        public RoleLook? Look;
        public AnimationClip? LookClip;
        public Dictionary<string, float>? FaceFrom;
        public Transform? ModelFrom;
        public PoseInfo? PoseFrom;
        public PoseInfo? PoseTo;
        public bool FaceApplied;
    }
}

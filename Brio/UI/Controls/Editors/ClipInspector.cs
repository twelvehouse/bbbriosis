using Brio.Capabilities.Actor;
using Brio.Entities.Actor;
using Brio.Game.Clips;
using Brio.Game.Stage;
using Brio.UI.Controls.Selectors;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using System;
using System.Linq;
using System.Numerics;

namespace Brio.UI.Controls.Editors;

public class ClipInspector(ClipTimelineService service)
{
    private static readonly ActionTimelineSelector _animationSelector = new("clip_animation_selector");

    public void Draw(ClipTrack track, AnimationClip clip)
    {
        var actor = service.ActorFor(track);
        var changed = false;

        ImGui.AlignTextToFramePadding();
        ImGui.Text(track.ActorName);
        ImGui.SameLine();
        changed |= DrawLook(track, clip);
        ImGui.Separator();

        changed |= DrawAnimation(clip);
        changed |= DrawTiming(track, clip, actor);
        ImGui.Separator();
        changed |= DrawPlayback(clip);

        if(changed)
            service.MarkDirty();
    }

    private bool DrawTiming(ClipTrack track, AnimationClip clip, ActorEntity? actor)
    {
        var changed = false;
        var blendIn = (float)clip.BlendIn;
        if(ImGui.DragFloat("Blend in (s)###clip_blend", ref blendIn, 0.05f, 0, 3, "%.2f"))
            clip.BlendIn = Math.Max(0, blendIn);
        if(ImGui.IsItemHovered())
            ImGui.SetTooltip("Smoothly morph from the previous motion into this clip (also when the timeline loops)");

        var playing = track.At(service.CurrentTime) == clip;
        using(ImRaii.Disabled(!playing || actor == null))
        {
            if(ImGui.Button("Fit to animation###clip_fit")
                && actor != null && actor.TryGetCapability<ActionTimelineCapability>(out var timeline)
                && AnimationClock.TryRead(timeline.Character, out _, out var duration))
            {
                ClipMath.ResizeEnd(track, clip, clip.Start + ClipMath.LoopSecondsOrLength(duration, clip.Speed, clip.Length));
                changed = true;
            }
        }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Make the clip as long as the animation plays once at this speed.\nMove the playhead into this clip first.");

        return changed;
    }

    private static bool DrawAnimation(AnimationClip clip)
    {
        var changed = false;

        var animation = (int)clip.Animation;
        ImGui.SetNextItemWidth(120);
        if(ImGui.InputInt("###clip_animation", ref animation, 0, 0))
        {
            clip.Animation = (ushort)Math.Clamp(animation, 0, ushort.MaxValue);
            changed = true;
        }

        ImGui.SameLine();
        if(ImGui.Button("Search###clip_animation_search"))
        {
            _animationSelector.Select(null, false);
            _animationSelector.AllowBlending = false;
            ImGui.OpenPopup("clip_animation_popup");
        }

        ImGui.SameLine();
        ImGui.Text("Animation");

        using(var popup = ImRaii.Popup("clip_animation_popup"))
        {
            if(popup.Success)
            {
                _animationSelector.Draw();
                if(_animationSelector.SelectionChanged && _animationSelector.Selected != null)
                {
                    clip.Animation = _animationSelector.Selected.TimelineId;
                    changed = true;
                    ImGui.CloseCurrentPopup();
                }
            }
        }

        var speed = clip.Speed;
        if(ImGui.SliderFloat("Speed###clip_speed", ref speed, 0.05f, 3, "%.2f"))
        {
            clip.Speed = speed;
            changed = true;
        }

        var loop = clip.LoopAnimation;
        if(ImGui.Checkbox("Loop animation###clip_loop", ref loop))
        {
            clip.LoopAnimation = loop;
            changed = true;
        }
        if(ImGui.IsItemHovered())
            ImGui.SetTooltip("Off: a one-shot motion stops on its last frame and holds it until the clip ends");

        var offset = (float)clip.AnimationOffset;
        if(ImGui.DragFloat("Animation start (s)###clip_offset", ref offset, 0.01f, 0, 60, "%.2f"))
        {
            clip.AnimationOffset = Math.Max(0, offset);
            changed = true;
        }

        return changed;
    }

    private static bool DrawPlayback(AnimationClip clip)
    {
        var changed = false;
        var mode = clip.Playback?.Mode ?? PlaybackMode.Normal;

        using(var combo = ImRaii.Combo("Playback###clip_playback", mode.ToString()))
        {
            if(combo.Success)
            {
                foreach(var option in Enum.GetValues<PlaybackMode>())
                {
                    if(!ImGui.Selectable(option.ToString(), option == mode))
                        continue;

                    if(option == PlaybackMode.Normal)
                        clip.Playback = null;
                    else
                        (clip.Playback ??= new PlaybackSettings()).Mode = option;
                    changed = true;
                }
            }
        }

        if(clip.Playback is not { } playback)
            return changed;

        var start = playback.Start;
        if(ImGui.DragFloat("After (s)###clip_playback_start", ref start, 0.05f, 0, 600, "%.2f"))
        {
            playback.Start = Math.Max(0, start);
            changed = true;
        }

        if(playback.Mode is PlaybackMode.Slow or PlaybackMode.Stop or PlaybackMode.Ramp)
        {
            var duration = playback.Duration;
            if(ImGui.DragFloat("For (s)###clip_playback_duration", ref duration, 0.05f, 0, 600, "%.2f"))
            {
                playback.Duration = Math.Max(0, duration);
                changed = true;
            }
        }

        if(playback.Mode == PlaybackMode.Slow)
        {
            var factor = playback.Factor;
            if(ImGui.SliderFloat("Speed x###clip_playback_factor", ref factor, 0.05f, 1, "%.2f"))
            {
                playback.Factor = factor;
                changed = true;
            }
        }
        else if(playback.Mode == PlaybackMode.Ramp)
        {
            var rampTo = playback.RampTo;
            if(ImGui.SliderFloat("Up to x###clip_playback_ramp", ref rampTo, 1, 4, "%.2f"))
            {
                playback.RampTo = rampTo;
                changed = true;
            }
        }

        return changed;
    }

    private bool DrawLook(ClipTrack track, AnimationClip clip)
    {
        var own = clip.OwnLook;
        var toggled = ImGui.Checkbox("Own state###clip_own_look", ref own);
        if(ImGui.IsItemHovered())
            ImGui.SetTooltip("While the playhead is in this clip, face, expression, pose, IK, anchor and model transform\nedits in the Briosis window belong to this clip only (the Briosis window gets a coloured border).\nElsewhere they edit the track's shared state.");
        if(!toggled)
            return false;

        if(own && clip.Look.Pose == null)
        {
            service.CaptureActiveLooks();
            clip.Look = track.BaseLook.Copy();
        }
        clip.OwnLook = own;
        return true;
    }
}

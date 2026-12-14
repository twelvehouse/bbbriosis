using Brio.Game.Clips;
using Brio.Game.Stage;
using Xunit;

namespace Brio.Tests;

public class ClipTests
{
    private static ClipTrack Track(params (double Start, double Length)[] clips)
    {
        var track = new ClipTrack();
        foreach(var (start, length) in clips)
            track.Clips.Add(new AnimationClip { Start = start, Length = length });
        return track;
    }

    [Fact]
    public void ClipLookupUsesHalfOpenRanges()
    {
        var track = Track((0, 2), (2, 3));

        Assert.Equal(0, track.At(1.99)!.Start);
        Assert.Equal(2, track.At(2)!.Start);
        Assert.Null(track.At(5));
        Assert.Null(track.At(-0.1));
    }

    [Fact]
    public void AnimationLoopsInsideTheClipRegardlessOfItsLength()
    {
        var clip = new AnimationClip { Start = 10, Length = 6 };

        Assert.Equal(0.5, ClipMath.AnimationTime(clip, 10.5, 1.2), 6);
        Assert.Equal(0.2, ClipMath.AnimationTime(clip, 11.4, 1.2), 6);
        Assert.Equal(1.0, ClipMath.AnimationTime(clip, 14.0, 1.5), 6);
    }

    [Fact]
    public void SpeedAndOffsetShiftTheAnimationTime()
    {
        var clip = new AnimationClip { Start = 0, Speed = 0.5f, AnimationOffset = 0.25 };

        Assert.Equal(0.75, ClipMath.AnimationTime(clip, 1.0, 2), 6);
    }

    [Fact]
    public void PlaybackModesIntegrateTheirSpeedCurve()
    {
        Assert.Equal(1 + 2 * 0.25 + 1, ClipMath.PlaybackElapsed(new PlaybackSettings { Mode = PlaybackMode.Slow, Start = 1, Duration = 2, Factor = 0.25f }, 4), 6);
        Assert.Equal(1 + 0 + 0.5, ClipMath.PlaybackElapsed(new PlaybackSettings { Mode = PlaybackMode.Stop, Start = 1, Duration = 2 }, 3.5), 6);
        Assert.Equal(2 + 1 + 2 * 0.5, ClipMath.PlaybackElapsed(new PlaybackSettings { Mode = PlaybackMode.Ramp, Start = 0, Duration = 2, RampTo = 2 }, 2.5), 6);
        Assert.Equal(1 + 0.25, ClipMath.PlaybackElapsed(new PlaybackSettings { Mode = PlaybackMode.Ramp, Start = 0, Duration = 2, RampTo = 2 }, 1), 6);
        Assert.Equal(1 - 2, ClipMath.PlaybackElapsed(new PlaybackSettings { Mode = PlaybackMode.Reverse, Start = 1 }, 3), 6);
        Assert.Equal(3, ClipMath.PlaybackElapsed(null, 3), 6);
    }

    [Fact]
    public void ReverseWrapsToTheEndOfTheAnimation()
    {
        var clip = new AnimationClip { Start = 0, Playback = new PlaybackSettings { Mode = PlaybackMode.Reverse } };

        Assert.Equal(1.7, ClipMath.AnimationTime(clip, 0.3, 2), 6);
    }

    [Fact]
    public void ClipsCannotOverlapWhenMovedOrResized()
    {
        var track = Track((0, 2), (5, 2));
        var second = track.Clips[1];

        ClipMath.MoveTo(track, second, 1);
        Assert.Equal(2, second.Start);

        ClipMath.ResizeStart(track, second, 0.5);
        Assert.Equal(2, second.Start);
        Assert.Equal(2, second.Length);

        var first = track.Clips[0];
        ClipMath.ResizeEnd(track, first, 10);
        Assert.Equal(2, first.End);
    }

    [Fact]
    public void AddingFitsTheGapAndRejectsOccupiedTime()
    {
        var track = Track((0, 2), (4, 2));

        Assert.Null(ClipMath.AddAt(track, 1, 3));
        var added = ClipMath.AddAt(track, 2.5, 3)!;
        Assert.Equal(1.5, added.Length, 6);
    }

    [Fact]
    public void SnapRoundsToTheStepOnlyWhenEnabled()
    {
        var timeline = new ClipTimeline { SnapStep = 0.5 };
        Assert.Equal(1.5, timeline.SnapTime(1.3));

        timeline.Snap = false;
        Assert.Equal(1.3, timeline.SnapTime(1.3));
    }

    [Fact]
    public void TimelineSurvivesAJsonRoundTrip()
    {
        var timeline = new ClipTimeline();
        timeline.Tracks.Add(new ClipTrack { ActorName = "Actor A", Clips = { new AnimationClip { Start = 1, Length = 2, Animation = 3771, Speed = 0.35f } } });

        var copy = ClipTimeline.FromJson(timeline.ToJson(default), default)!;

        Assert.Equal(timeline.ToJson(default), copy.ToJson(default));
        Assert.Equal(3771, copy.Tracks[0].Clips[0].Animation);
    }

    [Fact]
    public void OneShotClipHoldsItsLastFrameInsteadOfWrapping()
    {
        var clip = new AnimationClip { Start = 2, Length = 3, LoopAnimation = false };

        Assert.Equal(0.5, ClipMath.AnimationTime(clip, 2.5, 1.33), 5);
        Assert.Equal(1.33 - ClipMath.LastFrameMargin, ClipMath.AnimationTime(clip, 4.9, 1.33), 5);

        clip.LoopAnimation = true;
        Assert.Equal(2.9 % 1.33, ClipMath.AnimationTime(clip, 4.9, 1.33), 5);
    }

    [Fact]
    public void CameraKeysHoldAtTheEndsAndEaseBetween()
    {
        var track = new CameraTrack();
        CameraMath.SetKey(track, 2, new CameraPose(new(10, 0, 0), new(3.0f, 0, 0), 0, 1, default)).Ease = TweenCurve.Linear;
        CameraMath.SetKey(track, 0, new CameraPose(new(0, 0, 0), new(-3.0f, 0, 0), 0, 0.5f, default));
        CameraMath.SetKey(track, 0, new CameraPose(new(0, 0, 0), new(-3.0f, 0, 0), 0, 0.5f, default));

        Assert.Equal(2, track.Keys.Count);
        Assert.Equal(0, CameraMath.Evaluate(track, -1)!.Value.Position.X);
        Assert.Equal(10, CameraMath.Evaluate(track, 5)!.Value.Position.X);

        var middle = CameraMath.Evaluate(track, 1)!.Value;
        Assert.Equal(5, middle.Position.X, 3);
        Assert.Equal(0.75f, middle.FoV, 3);
        Assert.True(System.Math.Abs(middle.Rotation.X) > 3);

        Assert.True(CameraMath.Evaluate(track, 0.5)!.Value.Position.X < 2.5f);

        var timeline = new ClipTimeline { Camera = track };
        Assert.Equal(2, timeline.Length);
        Assert.Equal(timeline.ToJson(default), ClipTimeline.FromJson(timeline.ToJson(default), default)!.ToJson(default));
    }

    [Fact]
    public void OwnStateSurvivesSavingAndCopiesAreIndependent()
    {
        var pose = new PoseSnapshot
        {
            Model = [1, 2, 3, 0, 0, 0, 1, 1, 1, 1],
            Bones =
            {
                new PoseSnapshot.BoneEntry
                {
                    Bone = "j_te_r",
                    DefaultIk = new PoseSnapshot.IkEntry { Enabled = true, TwoJoint = [2, 1, 0, 0, 0, 1] },
                    Stacks = { new PoseSnapshot.StackEntry { Transform = [float.NaN, 0, 0, 0, 0, 0, 1, 0, 0, 0] } },
                    Follow = new PoseSnapshot.FollowEntry { Enabled = true, Anchor = System.Guid.NewGuid() },
                },
            },
        };
        var clip = new AnimationClip { OwnLook = true, Look = new RoleLook { Facial = { ["smile"] = 0.5f }, Expression = 7, Pose = pose } };
        var timeline = new ClipTimeline();
        timeline.Tracks.Add(new ClipTrack { ActorName = "a", Clips = { clip } });

        var loaded = ClipTimeline.FromJson(timeline.ToJson(default), default)!;
        Assert.Equal(timeline.ToJson(default), loaded.ToJson(default));
        Assert.True(loaded.Tracks[0].Clips[0].OwnLook);
        Assert.Same(loaded.Tracks[0].Clips[0].Look, loaded.Tracks[0].LookAt(loaded.Tracks[0].Clips[0]));

        var copy = clip.Look.Copy();
        copy.Facial["smile"] = 1;
        copy.Pose!.Bones[0].Stacks.Clear();
        Assert.Equal(0.5f, clip.Look.Facial["smile"]);
        Assert.Single(clip.Look.Pose!.Bones[0].Stacks);
    }

    [Fact]
    public void DuplicateCopiesOwnStateAndStaysIndependent()
    {
        var clip = new AnimationClip { Animation = 3771, LoopAnimation = false, BlendIn = 1, OwnLook = true, Look = new RoleLook { Expression = 7, Facial = { ["smile"] = 0.5f } } };

        var copy = clip.DuplicateAt(5, 2);
        copy.Look.Facial["smile"] = 1;

        Assert.NotEqual(clip.Id, copy.Id);
        Assert.Equal((5.0, 2.0), (copy.Start, copy.Length));
        Assert.True(copy.OwnLook);
        Assert.False(copy.LoopAnimation);
        Assert.Equal(7, copy.Look.Expression);
        Assert.Equal(0.5f, clip.Look.Facial["smile"]);
    }

    [Fact]
    public void SwappingKeepsTheGapAndTheSpan()
    {
        var track = Track((1, 2), (4, 1));
        var a = track.Clips[0];
        var b = track.Clips[1];

        Assert.Same(b, ClipMath.SwapWithNeighbour(track, a, later: true));

        Assert.Equal(1, b.Start);
        Assert.Equal(3, a.Start);
        Assert.Equal(5, a.End);
        Assert.Null(ClipMath.SwapWithNeighbour(track, a, later: true));
    }

    [Fact]
    public void SelectedClipsMoveTogetherUntilAClipThatStays()
    {
        var first = Track((0, 1), (2, 1), (6, 1));
        var second = Track((1, 1));
        var timeline = new ClipTimeline { Tracks = { first, second } };
        var moving = new System.Collections.Generic.HashSet<AnimationClip> { first.Clips[1], second.Clips[0] };

        var (min, max) = ClipMath.GroupRange(timeline, moving);

        Assert.Equal(-1, min);
        Assert.Equal(3, max);
    }

    [Fact]
    public void SavedPositionsFollowThePlayerToAnotherPlace()
    {
        var look = new RoleLook { Pose = new PoseSnapshot { Model = [10, 0, 5, 0, 0, 0, 1, 1, 1, 1] } };
        var timeline = new ClipTimeline { Camera = new CameraTrack { Keys = { new CameraKey { Position = [12, 1, 5] } } } };
        timeline.Tracks.Add(new ClipTrack { ActorName = "a", BaseLook = look });

        var json = timeline.ToJson(new System.Numerics.Vector3(10, 0, 5));
        var moved = ClipTimeline.FromJson(json, new System.Numerics.Vector3(100, 20, -3))!;

        Assert.Equal([100f, 20f, -3f], moved.Tracks[0].BaseLook.Pose!.Model[..3]);
        Assert.Equal([102f, 21f, -3f], moved.Camera!.Keys[0].Position);
        Assert.Equal(10, timeline.Tracks[0].BaseLook.Pose!.Model[0]);

        var old = timeline.ToJson(default).Replace("\"RelativePositions\": true", "\"RelativePositions\": false");
        Assert.Equal(10, ClipTimeline.FromJson(old, new System.Numerics.Vector3(100, 20, -3))!.Tracks[0].BaseLook.Pose!.Model[0]);
    }
}

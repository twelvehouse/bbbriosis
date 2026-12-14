using Brio.Game.Actor.Extensions;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Playback.Control;

namespace Brio.Game.Stage;

public static class AnimationClock
{
    public static unsafe bool TryRead(ICharacter character, out float time, out float duration)
    {
        time = 0;
        duration = 0;

        var control = BaseControl(character);
        if(control == null)
            return false;

        var anim = control->Binding.ptr->Animation.ptr;
        time = control->LocalTime;
        duration = anim->Duration;
        return duration > 0;
    }

    public static unsafe void SetTime(ICharacter character, float time)
    {
        var control = BaseControl(character);
        if(control != null)
            control->LocalTime = time;
    }

    // More than one while the game crossfades from the previous animation.
    public static unsafe int ControlCount(ICharacter character) => Controls(character, out _);

    // The newest control: during the game's crossfade the first one still plays the previous animation.
    private static unsafe hkaAnimationControl* BaseControl(ICharacter character)
    {
        Controls(character, out var newest);
        return newest;
    }

    private static unsafe int Controls(ICharacter character, out hkaAnimationControl* newest)
    {
        newest = null;
        var drawObj = character.Native()->GameObject.DrawObject;
        if(drawObj == null || drawObj->Object.GetObjectType() != ObjectType.CharacterBase)
            return 0;

        var skeleton = ((CharacterBase*)drawObj)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletonCount <= 0)
            return 0;

        var animated = skeleton->PartialSkeletons[0].GetHavokAnimatedSkeleton(0);
        if(animated == null)
            return 0;

        var count = 0;
        for(var c = 0; c < animated->AnimationControls.Length; c++)
        {
            var control = animated->AnimationControls[c].Value;
            if(control == null || control->hkaAnimationControl.Binding.ptr == null || control->hkaAnimationControl.Binding.ptr->Animation.ptr == null)
                continue;

            newest = &control->hkaAnimationControl;
            count++;
        }
        return count;
    }
}

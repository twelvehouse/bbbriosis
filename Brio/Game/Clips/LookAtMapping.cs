using Brio.Capabilities.Actor;
using Brio.Game.Actor;
using Brio.Game.Stage;
using System.Numerics;

namespace Brio.Game.Clips;

public static class LookAtMapping
{
    public static RoleLook.LookAtState? Capture(ActorDynamicPoseCapability face)
    {
        if(!face.IsEnabled || face.GetData() is not { } data)
            return null;

        return new RoleLook.LookAtState
        {
            Mode = (int)data.TargetMode,
            Type = (int)data.TargetType,
            Eyes = Pack(data.EyesTarget),
            Body = Pack(data.BodyTarget),
            Head = Pack(data.HeadTarget),
            EyesLock = data.EyesTargetLock,
            BodyLock = data.BodyTargetLock,
            HeadLock = data.HeadTargetLock,
            ActorTarget = face.IsSelectingActor ? data.EyesActorTarget : 0,
            SelectedActorName = face.IsSelectingActor ? face.SelectedActorName : "",
        };
    }

    public static void Apply(ActorDynamicPoseCapability face, RoleLook.LookAtState? state)
    {
        if(state == null)
        {
            if(face.IsEnabled)
                face.StopLookAt();
            face.IsEnabled = false;
            return;
        }

        if(!face.IsEnabled || face.GetData() == null)
            face.StartLookAt();
        face.IsEnabled = true;

        face.SetMode((LookAtTargetMode)state.Mode);
        face.SetTargetType((LookAtTargetType)state.Type);
        if(state.ActorTarget != 0)
        {
            face.SetActorTarget(true, LookAtTargetType.All, state.ActorTarget);
            face.SelectedActorName = state.SelectedActorName;
            face.IsSelectingActor = true;
            return;
        }

        face.IsSelectingActor = false;
        face.SetTargetLock(state.EyesLock, LookAtTargetType.Eyes, Unpack(state.Eyes));
        face.SetTargetLock(state.BodyLock, LookAtTargetType.Body, Unpack(state.Body));
        face.SetTargetLock(state.HeadLock, LookAtTargetType.Head, Unpack(state.Head));
    }

    private static float[] Pack(Vector3 v) => [v.X, v.Y, v.Z];

    private static Vector3 Unpack(float[] v) => v.Length >= 3 ? new Vector3(v[0], v[1], v[2]) : Vector3.Zero;
}

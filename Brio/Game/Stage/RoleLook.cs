using Brio.Game.Clips;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Brio.Game.Stage;

public sealed class RoleLook
{
    public Dictionary<string, float> Facial { get; set; } = [];
    public ushort Expression { get; set; }
    public ushort Lips { get; set; }
    public PoseSnapshot? Pose { get; set; }
    public LookAtState? LookAt { get; set; }

    public sealed class LookAtState
    {
        public int Mode { get; set; }
        public int Type { get; set; }
        public float[] Eyes { get; set; } = [0, 0, 0];
        public float[] Body { get; set; } = [0, 0, 0];
        public float[] Head { get; set; } = [0, 0, 0];
        public bool EyesLock { get; set; }
        public bool BodyLock { get; set; }
        public bool HeadLock { get; set; }
        public ulong ActorTarget { get; set; }
        public string SelectedActorName { get; set; } = "";
    }

    private static readonly JsonSerializerOptions CopyOptions = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public RoleLook Copy() => JsonSerializer.Deserialize<RoleLook>(JsonSerializer.Serialize(this, CopyOptions), CopyOptions)!;
}

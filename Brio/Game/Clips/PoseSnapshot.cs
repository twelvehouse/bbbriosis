using System;
using System.Collections.Generic;

namespace Brio.Game.Clips;

public sealed class PoseSnapshot
{
    public float[] Model { get; set; } = [];
    public List<BoneEntry> Bones { get; set; } = [];

    public sealed class BoneEntry
    {
        public string Bone { get; set; } = "";
        public int Partial { get; set; }
        public int Slot { get; set; }
        public int DefaultPropagation { get; set; }
        public int Mirror { get; set; }
        public IkEntry? DefaultIk { get; set; }
        public List<StackEntry> Stacks { get; set; } = [];
        public FollowEntry? Follow { get; set; }
    }

    public sealed class StackEntry
    {
        public int Propagate { get; set; }
        public float[] Transform { get; set; } = [];
        public IkEntry Ik { get; set; } = new();
    }

    public sealed record IkEntry
    {
        public bool Enabled { get; init; }
        public bool EnforceConstraints { get; init; } = true;
        public int[]? Ccd { get; init; }
        public float[]? TwoJoint { get; init; }

        public bool SameAs(IkEntry other) =>
            Enabled == other.Enabled && EnforceConstraints == other.EnforceConstraints
            && (Ccd ?? []).AsSpan().SequenceEqual(other.Ccd ?? [])
            && (TwoJoint ?? []).AsSpan().SequenceEqual(other.TwoJoint ?? []);
    }

    public sealed class FollowEntry
    {
        public bool Enabled { get; set; }
        public Guid Anchor { get; set; }
        public bool Position { get; set; }
        public bool Rotation { get; set; }
        public bool Scale { get; set; }
    }
}

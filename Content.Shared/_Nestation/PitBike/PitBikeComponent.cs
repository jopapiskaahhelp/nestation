using Robust.Shared.Audio;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Nestation.PitBike;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class PitBikeComponent : Component
{
    [DataField]
    public SoundSpecifier PuttSound = new SoundCollectionSpecifier("PitBikePutt");

    [DataField]
    public SoundSpecifier StartSound = new SoundPathSpecifier("/Audio/_Nestation/PitBike/pitbike_start.ogg");

    [DataField]
    public SoundSpecifier RevSound = new SoundCollectionSpecifier("PitBikeRev");

    [DataField]
    public SoundSpecifier RunSound = new SoundCollectionSpecifier("PitBikeRun");

    [DataField]
    public float MinSpeed = 0.5f;

    [DataField]
    public float MaxSpeed = 9f;

    [DataField]
    public float SlowInterval = 0.55f;

    [DataField]
    public float FastInterval = 0.13f;

    [DataField]
    public float MinPitch = 0.85f;

    [DataField]
    public float MaxPitch = 1.3f;

    [DataField]
    public float PuttVolume = -6f;

    [DataField]
    public float RunInterval = 1f;

    [DataField]
    public float RunMinPitch = 0.9f;

    [DataField]
    public float RunMaxPitch = 1.25f;

    [DataField]
    public float RevDelay = 1.8f;

    public bool Moving;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextPutt;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextRun;
}

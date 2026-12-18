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

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextPutt;
}

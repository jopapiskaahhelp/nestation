using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Nestation.BayonetCharge;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class BayonetChargeComponent : Component
{
    [DataField]
    public string SlotId = "gun_bayonet";

    [DataField]
    public EntProtoId Action = "ActionBayonetCharge";

    [DataField, AutoNetworkedField]
    public EntityUid? ActionEntity;

    [DataField]
    public float SpeedMultiplier = 1.4f;

    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(5);

    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromMinutes(2);

    [DataField]
    public float DefaultCritMultiplier = 9f;

    [DataField]
    public SoundSpecifier ChargeSound = new SoundCollectionSpecifier("BayonetChargeScreams");

    [DataField]
    public SoundSpecifier RingSound = new SoundPathSpecifier("/Audio/_Nestation/BayonetCharge/bayonet_ring.ogg");

    [DataField]
    public float RingVolume = -12f;

    [DataField, AutoNetworkedField]
    public bool AddedMelee;
}

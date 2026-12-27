// Nestation New City CC BY-NC 3.0
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class UwFlagComponent : Component
{
    [DataField, AutoNetworkedField]
    public string Point = "A";

    [DataField("owner"), AutoNetworkedField]
    public UwTeam OwnerTeam;

    [DataField, AutoNetworkedField]
    public UwTeam Actor;

    [DataField, AutoNetworkedField]
    public UwFlagState State;

    [DataField, AutoNetworkedField]
    public TimeSpan StateStart;

    [DataField, AutoNetworkedField]
    public TimeSpan StateEnd;

    [DataField, AutoNetworkedField]
    public bool Locked;

    [DataField]
    public UwStage Stage;

    [DataField]
    public int Order;

    [DataField]
    public float Duration = 5f;

    [DataField]
    public float Range = 2f;

    [ViewVariables]
    public EntityUid? Worker;

    [ViewVariables]
    public DoAfterId? WorkId;
}

[Serializable, NetSerializable]
public sealed partial class UwFlagDoAfterEvent : SimpleDoAfterEvent
{
}

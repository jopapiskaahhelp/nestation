// Nestation New City CC BY-NC 3.0
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class UwGateComponent : Component
{
    [DataField, AutoNetworkedField]
    public UwTeam Team;

    [DataField]
    public float BombTime = 10f;

    [DataField]
    public float Range = 2f;

    [ViewVariables]
    public EntityUid? Worker;

    [ViewVariables]
    public DoAfterId? WorkId;
}

[Serializable, NetSerializable]
public sealed partial class UwGateBombDoAfterEvent : SimpleDoAfterEvent
{
}

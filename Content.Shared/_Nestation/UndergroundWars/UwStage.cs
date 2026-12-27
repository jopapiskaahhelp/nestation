// Nestation New City CC BY-NC 3.0
using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[Serializable, NetSerializable]
public enum UwStage : byte
{
    None,
    Surface,
    Throne,
}

[RegisterComponent]
public sealed partial class UwStageSpawnComponent : Component
{
    [DataField(required: true)]
    public UwStage Stage;

    [DataField(required: true)]
    public UwTeam Team;

    [DataField]
    public int Step = 1;
}

[RegisterComponent]
public sealed partial class UwKingComponent : Component
{
    [ViewVariables]
    public bool Exposed;

    [ViewVariables]
    public bool Done;

    public int Index;
    public bool WasMoving;
    public System.Numerics.Vector2 MoveDir;
}

[RegisterComponent]
public sealed partial class UwKingPathComponent : Component
{
    [DataField]
    public int Order;
}

[RegisterComponent]
public sealed partial class UwKingDoorComponent : Component
{
    [DataField]
    public float BombTime = 5f;

    [DataField]
    public float Range = 2.5f;

    [ViewVariables]
    public EntityUid? Worker;

    [ViewVariables]
    public DoAfterId? WorkId;
}

[RegisterComponent]
public sealed partial class UwMinerComponent : Component;

[RegisterComponent]
public sealed partial class UwMineComponent : Component
{
    [DataField]
    public UwTeam Team;
}

public sealed partial class UwPlaceMineEvent : InstantActionEvent;

[Serializable, NetSerializable]
public sealed partial class UwPlaceMineDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class UwKingDoorDoAfterEvent : SimpleDoAfterEvent;

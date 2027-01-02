// Nestation New City CC BY-NC 3.0
using Content.Shared.Actions;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[RegisterComponent]
public sealed partial class UwSandbagBuilderComponent : Component
{
    [DataField]
    public int Left = 2;
}

public sealed partial class UwSandbagActionEvent : InstantActionEvent;

[Serializable, NetSerializable]
public sealed class UwSandbagStartEvent : EntityEventArgs;

[Serializable, NetSerializable]
public sealed class UwSandbagPlaceEvent : EntityEventArgs
{
    public NetCoordinates Coordinates;
    public Direction Direction;

    public UwSandbagPlaceEvent(NetCoordinates coordinates, Direction direction)
    {
        Coordinates = coordinates;
        Direction = direction;
    }
}

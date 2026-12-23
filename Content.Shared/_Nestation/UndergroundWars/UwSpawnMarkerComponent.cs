// Nestation New City CC BY-NC 3.0
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[Serializable, NetSerializable]
public enum UwSpawnKind : byte
{
    DeepStart,
    SurfaceStart,
    Captured,
}

[RegisterComponent, NetworkedComponent]
public sealed partial class UwSpawnMarkerComponent : Component
{
    [DataField]
    public UwSpawnKind Kind;
}

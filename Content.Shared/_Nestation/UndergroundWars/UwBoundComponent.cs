// Nestation New City CC BY-NC 3.0
using Robust.Shared.GameStates;

namespace Content.Shared._Nestation.UndergroundWars;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class UwBoundComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? BoundTo;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class UwBackpackComponent : Component
{
}

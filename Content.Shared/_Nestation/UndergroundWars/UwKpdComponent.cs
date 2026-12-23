// Nestation New City CC BY-NC 3.0
using Robust.Shared.GameStates;

namespace Content.Shared._Nestation.UndergroundWars;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class UwKpdComponent : Component
{
    [DataField, AutoNetworkedField]
    public UwTeam Team;
}

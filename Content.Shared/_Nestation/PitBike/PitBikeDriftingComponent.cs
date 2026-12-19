using Robust.Shared.GameStates;

namespace Content.Shared._Nestation.PitBike;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PitBikeDriftingComponent : Component
{
    [DataField, AutoNetworkedField]
    public int Sign;
}

using Robust.Shared.GameStates;

namespace Content.Shared._Nestation.PitBike;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PitBikeRiderComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Bike;

    [DataField, AutoNetworkedField]
    public int Seat = -1;
}

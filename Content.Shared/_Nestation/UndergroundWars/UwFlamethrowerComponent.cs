// Nestation New City CC BY-NC 3.0
using Robust.Shared.GameStates;

namespace Content.Shared._Nestation.UndergroundWars;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class UwFlamethrowerComponent : Component
{
    [DataField]
    public float BurnTime = 6f;

    [DataField]
    public float RefillTime = 12f;

    [DataField, AutoNetworkedField]
    public float Fuel = 1f;

    [DataField, AutoNetworkedField]
    public bool Empty;

    [ViewVariables]
    public TimeSpan LastShot;

    [ViewVariables]
    public TimeSpan LastAttempt;
}

// Nestation New City CC BY-NC 3.0
using Robust.Shared.GameStates;

namespace Content.Shared._Nestation.UndergroundWars;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class UwReloadGunComponent : Component
{
    [DataField]
    public float ReloadTime = 6f;

    [DataField, AutoNetworkedField]
    public bool Reloading;

    [DataField, AutoNetworkedField]
    public TimeSpan ReloadEnd;
}

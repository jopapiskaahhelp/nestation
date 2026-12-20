// Nestation New City CC BY-NC 3.0
// Adapted from Afgan14 (taken from Afgan14; original license applies).
using Robust.Shared.GameStates;

namespace Content.Shared._Nestation.Afghanistan.Telescope;

/// <summary>
/// Lets the holder of this item look further in the direction of the cursor (scopes, binoculars).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class TelescopeComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Divisor = 0.1f;

    [DataField, AutoNetworkedField]
    public float LerpAmount = 0.1f;

    [ViewVariables]
    public EntityUid? LastEntity;
}

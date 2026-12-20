// Nestation New City CC BY-NC 3.0
// Adapted from Afgan14 (taken from Afgan14; original license applies).
using Robust.Shared.GameStates;

namespace Content.Shared._Nestation.Afghanistan.HolyStamp;

/// <summary>
/// Blessing stamp. When used on a melee weapon it multiplies the weapon damage by <see cref="DamageMultiplier"/>.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class HolyStampComponent : Component
{
    [DataField]
    public float DamageMultiplier = 5.0f;
}

/// <summary>
/// Marker added to a weapon after it was blessed, so it can't be blessed twice.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class BlessedMeleeComponent : Component
{
}

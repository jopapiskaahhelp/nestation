// Nestation New City CC BY-NC 3.0
using Robust.Shared.Network;

namespace Content.Server._Nestation.UndergroundWars;

[RegisterComponent]
public sealed partial class UwClassComponent : Component
{
    [DataField]
    public string JobId = string.Empty;

    public NetUserId? User;
    public NetUserId? LastAttacker;
    public TimeSpan LastHit;
    public bool Lost;
}

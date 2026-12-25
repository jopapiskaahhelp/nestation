// Nestation New City CC BY-NC 3.0
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[Serializable, NetSerializable]
public sealed class UwBoundaryEvent : EntityEventArgs
{
    public float TimeLeft;
}

[Serializable, NetSerializable]
public sealed class UwOutroEvent : EntityEventArgs
{
    public const float Duration = 22.5f;

    public UwTeam Winner;
    public bool Breach;
    public int DeepLosses;
    public int SurfaceLosses;
}

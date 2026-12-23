// Nestation New City CC BY-NC 3.0
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[Serializable, NetSerializable]
public enum UwDenyReason : byte
{
    Autobalance,
    ClassLimit,
}

[Serializable, NetSerializable]
public sealed class UwJoinDeniedEvent : EntityEventArgs
{
    public UwDenyReason Reason;

    public UwJoinDeniedEvent(UwDenyReason reason)
    {
        Reason = reason;
    }
}

[Serializable, NetSerializable]
public sealed class UwRespawnRequestEvent : EntityEventArgs
{
}

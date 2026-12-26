// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[RegisterComponent, NetworkedComponent]
public sealed partial class UwThrowingKnifeComponent : Component
{
    [DataField]
    public float Range = 7f;

    [DataField]
    public float Speed = 14f;

    [DataField]
    public float Cooldown = 0.8f;
}

[Serializable, NetSerializable]
public sealed class UwThrowKnifeEvent : EntityEventArgs
{
    public NetEntity Knife;
    public Vector2 Target;

    public UwThrowKnifeEvent(NetEntity knife, Vector2 target)
    {
        Knife = knife;
        Target = target;
    }
}

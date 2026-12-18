// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.Residents;

[Serializable, NetSerializable]
public enum ResidentFinisherKind : byte
{
    Pounce,
    Neck,
    Slam,
}

[Serializable, NetSerializable]
public sealed class ResidentFinisherEvent : EntityEventArgs
{
    public readonly NetEntity Zombie;
    public readonly NetEntity Victim;
    public readonly ResidentFinisherKind Kind;

    public ResidentFinisherEvent(NetEntity zombie, NetEntity victim, ResidentFinisherKind kind)
    {
        Zombie = zombie;
        Victim = victim;
        Kind = kind;
    }
}

[Serializable, NetSerializable]
public sealed class ResidentFeastEvent : EntityEventArgs
{
    public readonly NetEntity Victim;
    public readonly NetEntity[] Zombies;
    public readonly Vector2[] Dirs;

    public ResidentFeastEvent(NetEntity victim, NetEntity[] zombies, Vector2[] dirs)
    {
        Victim = victim;
        Zombies = zombies;
        Dirs = dirs;
    }
}

public readonly record struct ResidentFinisherTiming(float Reach, float Event, float End, float Bite, float Gap, float PullGap, float Spray);

public static class ResidentFinisherTimings
{
    public static ResidentFinisherTiming Get(ResidentFinisherKind kind)
    {
        return kind switch
        {
            ResidentFinisherKind.Pounce => new ResidentFinisherTiming(0.4f, 0.4f, 2.8f, 0.45f, 0.8f, 0.8f, 1.4f),
            ResidentFinisherKind.Neck => new ResidentFinisherTiming(0.5f, 0.9f, 3.0f, 0.5f, 0.85f, 0.55f, 0.9f),
            _ => new ResidentFinisherTiming(0.45f, 0.85f, 3.0f, 0.4f, 0.8f, 0.8f, 1.2f),
        };
    }
}

public static class ResidentFeastTimings
{
    public const int Size = 3;
    public const float Approach = 0.9f;
    public const float StandStart = 5.0f;
    public const float StandEnd = 5.9f;
    public const float GoreAt = 6.3f;
    public const float FeedEnd = 10.9f;
    public const float Total = 11.4f;
    public const float MiddleDist = 0.3f;
    public const float SideDist = 0.62f;
}

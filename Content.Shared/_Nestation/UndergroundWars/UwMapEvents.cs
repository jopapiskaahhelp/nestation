// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared.Actions;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

public sealed partial class OpenUwMapEvent : InstantActionEvent
{
}

public static class UwMapTile
{
    public const byte Empty = 0;
    public const byte Floor = 1;
    public const byte Wall = 2;
}

[Serializable, NetSerializable]
public sealed class UwMapLayout
{
    public Vector2i Origin;
    public int Width;
    public int Height;
    public byte[] Tiles = Array.Empty<byte>();

    public bool SameAs(UwMapLayout other)
    {
        return Origin == other.Origin
               && Width == other.Width
               && Height == other.Height
               && Tiles.AsSpan().SequenceEqual(other.Tiles);
    }
}

[Serializable, NetSerializable]
public sealed class UwMapPoint
{
    public string Name = string.Empty;
    public Vector2 Pos;
    public UwTeam Owner;

    public UwMapPoint()
    {
    }

    public UwMapPoint(string name, Vector2 pos, UwTeam owner)
    {
        Name = name;
        Pos = pos;
        Owner = owner;
    }
}

[Serializable, NetSerializable]
public sealed class UwMapOpenEvent : EntityEventArgs
{
    public UwMapLayout Layout;

    public UwMapOpenEvent(UwMapLayout layout)
    {
        Layout = layout;
    }
}

[Serializable, NetSerializable]
public sealed class UwMapLayoutEvent : EntityEventArgs
{
    public UwMapLayout Layout;

    public UwMapLayoutEvent(UwMapLayout layout)
    {
        Layout = layout;
    }
}

[Serializable, NetSerializable]
public sealed class UwMapUpdateEvent : EntityEventArgs
{
    public Vector2 Self;
    public List<UwMapPoint> Points;

    public UwMapUpdateEvent(Vector2 self, List<UwMapPoint> points)
    {
        Self = self;
        Points = points;
    }
}

[Serializable, NetSerializable]
public sealed class UwMapCloseEvent : EntityEventArgs
{
}

[Serializable, NetSerializable]
public sealed class UwMapClosedEvent : EntityEventArgs
{
}

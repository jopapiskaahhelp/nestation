// Nestation New City CC BY-NC 3.0
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[Serializable, NetSerializable]
public enum UwGateVisuals : byte
{
    Breached,
}

[Serializable, NetSerializable]
public sealed class UwScoreRow
{
    public string Name = string.Empty;
    public UwTeam Team;
    public int Kills;
}

[Serializable, NetSerializable]
public sealed class UwScoreboardEvent : EntityEventArgs
{
    public List<UwScoreRow> Rows = new();
}

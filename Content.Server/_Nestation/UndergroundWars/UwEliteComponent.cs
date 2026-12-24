// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;

namespace Content.Server._Nestation.UndergroundWars;

[RegisterComponent]
public sealed partial class UwEliteComponent : Component
{
    public UwTeam Enemy;
    public Vector2i Home;
    public EntityUid? Target;
    public bool Returning;
    public readonly List<Vector2i> Path = new();
    public readonly Dictionary<EntityUid, TimeSpan> Ignored = new();
    public Vector2i PathGoal;
    public TimeSpan NextThink;
    public TimeSpan NextBayonet;
    public TimeSpan NextRepath;
    public TimeSpan NextStrafe;
    public TimeSpan NextStuck;
    public TimeSpan RetreatUntil;
    public Vector2 MoveDir;
    public Vector2 LastPos;
    public float Strafe = 1f;
    public int StuckCount;
    public bool WasMoving;
}

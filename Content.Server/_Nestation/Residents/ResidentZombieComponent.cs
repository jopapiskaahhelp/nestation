// Nestation New City CC BY-NC 3.0
using System.Numerics;

namespace Content.Server._Nestation.Residents;

[RegisterComponent]
public sealed partial class ResidentZombieComponent : Component
{
    public EntityUid? Leader;
    public EntityUid? Prey;
    public EntityUid? PatrolWaypoint;
    public Vector2? LastKnown;
    public Vector2? Noise;
    public Vector2? LastPos;
    public Vector2? Anchor;
    public ZombieTactic Tactic;
    public int Horde = 1;
    public int Slot;
    public int DodgeSide = 1;
    public float Phase;
    public bool Quiet;

    public TimeSpan NextThink;
    public TimeSpan NextReplan;
    public TimeSpan NextPatrol;
    public TimeSpan LastKnownAt;
    public TimeSpan NoiseAt;
    public TimeSpan LastPreySeen;
    public TimeSpan DodgeUntil;
    public TimeSpan LurkUntil;
    public TimeSpan LastMoved;
    public TimeSpan Born;

    public EntityUid? Attacker;
    public TimeSpan AttackedAt;

    // Electrified obstacle handling.
    public Vector2? Ambush;
    public TimeSpan AmbushSince;
    public TimeSpan NextDetour;
    public List<Robust.Shared.Maths.Vector2i> Detour = new();
}

// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.Electrocution;
using Content.Server.NPC.Components;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    [Dependency] private ElectrocutionSystem _electrocution = default!;

    private const int ZombieAmbushLimit = 2;
    private static readonly TimeSpan ZombieAmbushTime = TimeSpan.FromMinutes(3);

    private bool TryFindShock(EntityUid uid, MapCoordinates from, Vector2 target, out EntityUid shock)
    {
        shock = default;

        var to = target - from.Position;
        var length = to.Length();
        if (length < 0.5f || length > 20f)
            return false;

        var ray = new CollisionRay(from.Position, to / length, (int) CollisionGroup.MobMask);
        foreach (var hit in _physics.IntersectRay(from.MapId, ray, length, uid, false))
        {
            if (!_electrocution.IsElectrified(hit.HitEntity))
                continue;

            shock = hit.HitEntity;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Goes around a live grille between the zombie and what it wants, or waits in front of it.
    /// </summary>
    private bool ZombieAvoidShock(EntityUid uid, ResidentComponent comp, ResidentZombieComponent z, MapCoordinates map, TimeSpan now)
    {
        Vector2? target = null;
        if (z.Prey is { } prey && Exists(prey))
            target = _transform.GetWorldPosition(prey);
        else if (z.Noise is { } fresh && (z.Ambush == null || z.NoiseAt > z.AmbushSince))
            target = fresh;
        else if (z.LastKnown is { } known && now - z.LastKnownAt < TimeSpan.FromSeconds(40))
            target = known;

        if (target is not { } goalPos || !TryFindShock(uid, map, goalPos, out var shock))
        {
            z.Ambush = null;
            z.Detour.Clear();
            return false;
        }

        RemComp<NPCMeleeCombatComponent>(uid);
        comp.Walking = false;

        if (now >= z.NextDetour)
        {
            z.NextDetour = now + TimeSpan.FromSeconds(2);
            z.Detour.Clear();

            if (TryGetTile(Transform(uid).Coordinates, out var gridUid, out var grid, out var start))
            {
                var goal = _maps.WorldToTile(gridUid, grid, goalPos);
                TryCadetPath(uid, gridUid, grid, start, goal, z.Detour);
            }
        }

        if (z.Detour.Count > 0 && _transform.GetGrid(uid) is { } current && TryComp<Robust.Shared.Map.Components.MapGridComponent>(current, out var currentGrid))
        {
            var here = _maps.WorldToTile(current, currentGrid, map.Position);
            var reached = z.Detour.IndexOf(here);
            if (reached >= 0)
                z.Detour.RemoveRange(0, reached + 1);

            if (z.Detour.Count > 0)
            {
                z.Ambush = null;
                var step = z.Detour[Math.Min(1, z.Detour.Count - 1)];
                GoTo(uid, comp, _maps.GridTileToLocal(current, currentGrid, step), 0.2f, false);
                return true;
            }
        }

        var shockPos = _transform.GetWorldPosition(shock);

        if (z.Ambush == null)
        {
            if (CountAmbushers(uid, shockPos) >= ZombieAmbushLimit)
            {
                AbandonTarget(comp, z, now);
                StopMoving(uid);
                return false;
            }

            var away = map.Position - shockPos;
            away = away.LengthSquared() > 0.01f ? Vector2.Normalize(away) : Vector2.UnitY;
            z.Ambush = shockPos + away * 1.5f;
            z.AmbushSince = now;
        }

        if (now - z.AmbushSince > ZombieAmbushTime)
        {
            z.Ambush = null;
            AbandonTarget(comp, z, now);
            return false;
        }

        z.Tactic = ZombieTactic.Lurk;
        if (z.LastKnown != null)
            z.LastKnownAt = now;

        if ((z.Ambush.Value - map.Position).Length() > 0.6f && TryResolveNear(map.MapId, z.Ambush.Value, out var coords))
        {
            GoTo(uid, comp, coords, 0.4f, false);
            return true;
        }

        StopMoving(uid);
        FaceToward(uid, shock);
        return true;
    }

    private int CountAmbushers(EntityUid uid, Vector2 shockPos)
    {
        var count = 0;
        var query = EntityQueryEnumerator<ResidentZombieComponent>();
        while (query.MoveNext(out var other, out var zombie))
        {
            if (other != uid && zombie.Ambush is { } spot && _mobState.IsAlive(other) && (spot - shockPos).Length() < 4f)
                count++;
        }

        return count;
    }
}

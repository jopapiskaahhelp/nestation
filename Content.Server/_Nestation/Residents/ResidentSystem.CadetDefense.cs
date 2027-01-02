// Nestation New City CC BY-NC 3.0
using Content.Shared.GameTicking;
using Content.Shared.Mindshield.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Zombies;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private const int FallenCadetsToFortify = 2;
    private const float FortifiedRange = 10f;

    private int _fallenCadets;

    private void ResetCadets(RoundRestartCleanupEvent args)
    {
        _fallenCadets = 0;
        _kill.Clear();
    }

    private void CadetFortify(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TimeSpan now)
    {
        if (cadet.Mode != CadetMode.None)
            CadetEnd(uid, comp, cadet, now);

        StopMoving(uid);
        cadet.Fortified = true;

        if (!TryGetTile(Transform(uid).Coordinates, out var gridUid, out var grid, out var center))
            return;

        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                var tile = center + new Vector2i(x, y);
                if (tile == center || !CadetTileFree(gridUid, grid, tile))
                    continue;

                var bag = Spawn("MarineSandbag", _maps.GridTileToLocal(gridUid, grid, tile));
                _transform.SetLocalRotation(bag, Direction.South.ToAngle());
            }
        }

        Say(uid, comp, "cadet-fortify", force: true);
    }

    private bool CadetTileFree(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        if (!_maps.TryGetTileRef(gridUid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty
            || _turf.IsTileBlocked(tileRef, CollisionGroup.MobMask))
        {
            return false;
        }

        foreach (var (other, _) in _lookup.GetEntitiesInRange<MobStateComponent>(
                     _transform.ToMapCoordinates(_maps.GridTileToLocal(gridUid, grid, tile)), 0.5f, LookupFlags.Dynamic))
        {
            return false;
        }

        return true;
    }

    // Behind the sandbags: shoot anything that moves, unless it is mindshielded or a fellow cadet.
    private void ThinkCadetFortified(EntityUid uid, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        StopMoving(uid);

        var coords = _transform.GetMapCoordinates(uid, xform);
        EntityUid? best = null;
        var bestDistance = float.MaxValue;

        foreach (var (other, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, FortifiedRange, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other == uid || !_mobState.IsAlive(other) || HasComp<MindShieldComponent>(other)
                || HasComp<SecurityCadetComponent>(other) && !HasComp<ZombieComponent>(other)
                || _physics.GetMapLinearVelocity(other).Length() < 0.3f)
            {
                continue;
            }

            var distance = (_transform.GetWorldPosition(other) - coords.Position).LengthSquared();
            if (distance >= bestDistance || !_examine.InRangeUnOccluded(uid, other, FortifiedRange))
                continue;

            bestDistance = distance;
            best = other;
        }

        if (best is not { } target)
            return;

        DrawSidearm(uid, cadet);
        FaceToward(uid, target);
        CadetShoot(uid, cadet, xform, target, false, now);
    }
}

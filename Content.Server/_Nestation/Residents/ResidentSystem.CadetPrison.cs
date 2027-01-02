// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    [Dependency] private SharedMoverController _mover = default!;

    private const int CadetPathLimit = 3000;
    private const int CadetRoomLimit = 400;

    private static readonly Vector2i[] CadetSteps = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    // Targets that cadets shoot to death instead of arresting.
    private readonly HashSet<EntityUid> _kill = new();

    private void CadetCondemn(EntityUid target)
    {
        if (HasComp<ZombieComponent>(target))
            return;

        _kill.Add(target);
        _wanted.Remove(target);
        RemComp<CadetPrisonerComponent>(target);
    }

    private bool ScanCondemned(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (_kill.Count == 0 || cadet.Mode == CadetMode.Fire && cadet.Incident is CadetIncident.Kill or CadetIncident.Hostile)
            return false;

        foreach (var target in _kill)
        {
            if (!CadetValid(target))
            {
                _kill.Remove(target);
                return false;
            }

            if (Transform(target).MapID != xform.MapID || !_examine.InRangeUnOccluded(uid, target, SightRange))
                continue;

            if (cadet.Mode != CadetMode.None)
                CadetEnd(uid, comp, cadet, now);

            DrawSidearm(uid, cadet);
            StartCadetIncident(uid, comp, cadet, target, CadetIncident.Kill, CadetMode.Fire, now);
            Say(uid, comp, "cadet-escaped", NameOf(target), force: true);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Anyone who attacks or floors the cadet who is dealing with them gets shot.
    /// </summary>
    private void CheckCadetAttacked()
    {
        var query = EntityQueryEnumerator<SecurityCadetComponent>();
        while (query.MoveNext(out var uid, out var cadet))
        {
            if (cadet.Mode is CadetMode.None or CadetMode.Fire || cadet.Offender is not { } target || !CadetValid(target))
                continue;

            var attacked = _lastHit.TryGetValue(target, out var hit) && hit >= cadet.ArrestStarted
                && _lastVictim.TryGetValue(target, out var victim) && victim == uid;

            var floored = _standing.IsDown(uid)
                && (_transform.GetWorldPosition(target) - _transform.GetWorldPosition(uid)).Length() <= 3f;

            if (attacked || floored)
                CadetCondemn(target);
        }
    }

    private bool TryGetTile(EntityCoordinates coords, out EntityUid gridUid, out MapGridComponent grid, out Vector2i tile)
    {
        tile = default;
        grid = default!;
        var map = _transform.ToMapCoordinates(coords);

        if (!_maps.TryFindGridAt(map.MapId, map.Position, out gridUid, out var found))
            return false;

        grid = found;
        tile = _maps.WorldToTile(gridUid, grid, map.Position);
        return true;
    }

    private bool CadetCanOpen(EntityUid uid, EntityUid door, DoorComponent comp)
    {
        return comp.State != DoorState.Welded
            && _receiver.IsPowered(door)
            && !(TryComp<DoorBoltComponent>(door, out var bolt) && bolt.BoltsDown)
            && _accessReader.IsAllowed(uid, door);
    }

    private bool CadetStepClear(EntityUid uid, EntityUid gridUid, MapGridComponent grid, Vector2i from, Vector2i to, bool room)
    {
        if (!_maps.TryGetTileRef(gridUid, grid, to, out var tileRef) || tileRef.Tile.IsEmpty)
            return false;

        if (room)
        {
            // The prison room ends at doors and turnstiles, open or not.
            foreach (var anchored in _maps.GetAnchoredEntities(gridUid, grid, to))
            {
                if (HasComp<DoorComponent>(anchored) || HasComp<Content.Shared.Doors.Components.TurnstileComponent>(anchored))
                    return false;
            }
        }

        var a = _transform.ToMapCoordinates(_maps.GridTileToLocal(gridUid, grid, from));
        var b = _transform.ToMapCoordinates(_maps.GridTileToLocal(gridUid, grid, to));
        var dir = b.Position - a.Position;
        var length = dir.Length();
        dir /= length;

        var ray = new CollisionRay(a.Position, dir, (int) CollisionGroup.MobMask);
        foreach (var hit in _physics.IntersectRay(a.MapId, ray, length, uid, false))
        {
            var ent = hit.HitEntity;
            if (!Transform(ent).Anchored)
                continue;

            if (room)
            {
                if (HasComp<ClimbableComponent>(ent))
                    continue;

                return false;
            }

            if (TryComp<DoorComponent>(ent, out var door))
            {
                if (door.State == DoorState.Open || CadetCanOpen(uid, ent, door))
                    continue;

                return false;
            }

            // Turnstiles only let someone with access through, and only one way.
            if (HasComp<Content.Shared.Doors.Components.TurnstileComponent>(ent)
                && Vector2.Dot(dir, _transform.GetWorldRotation(ent).ToWorldVec()) > 0.7f
                && _accessReader.IsAllowed(uid, ent))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private bool TryCadetPath(EntityUid uid, EntityUid gridUid, MapGridComponent grid, Vector2i start, Vector2i goal, List<Vector2i> path)
    {
        path.Clear();

        var from = new Dictionary<Vector2i, Vector2i> { [start] = start };
        var open = new Queue<Vector2i>();
        open.Enqueue(start);

        while (open.Count > 0 && from.Count < CadetPathLimit)
        {
            var current = open.Dequeue();
            if (current == goal)
            {
                for (var step = goal; step != start; step = from[step])
                    path.Add(step);

                path.Reverse();
                return true;
            }

            foreach (var offset in CadetSteps)
            {
                var next = current + offset;
                if (from.ContainsKey(next) || !CadetStepClear(uid, gridUid, grid, current, next, false))
                    continue;

                from[next] = current;
                open.Enqueue(next);
            }
        }

        return false;
    }

    private HashSet<Vector2i> FloodRoom(EntityUid uid, EntityUid gridUid, MapGridComponent grid, Vector2i start)
    {
        var room = new HashSet<Vector2i> { start };
        var open = new Queue<Vector2i>();
        open.Enqueue(start);

        while (open.Count > 0 && room.Count < CadetRoomLimit)
        {
            var current = open.Dequeue();
            foreach (var offset in CadetSteps)
            {
                var next = current + offset;
                if (!room.Contains(next) && CadetStepClear(uid, gridUid, grid, current, next, true))
                {
                    room.Add(next);
                    open.Enqueue(next);
                }
            }
        }

        return room;
    }

    /// <summary>
    /// Walks the cadet along its own tile route. Normal NPC pathfinding treats turnstiles as walls.
    /// </summary>
    private void CadetMarch(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityCoordinates destination, TimeSpan now)
    {
        if (!TryGetTile(destination, out var gridUid, out var grid, out var goal)
            || !TryGetTile(Transform(uid).Coordinates, out var ownGrid, out _, out var start)
            || ownGrid != gridUid)
        {
            CadetStopMarch(cadet);
            GoTo(uid, comp, destination, 1f, true);
            return;
        }

        var stale = cadet.MarchGoal != goal
            || cadet.MarchPath.Count == 0
            || (cadet.MarchPath[0] - start).LengthSquared > 2;

        if (stale && now >= cadet.NextMarchPath)
        {
            cadet.NextMarchPath = now + TimeSpan.FromSeconds(1);
            cadet.MarchGoal = goal;
            TryCadetPath(uid, gridUid, grid, start, goal, cadet.MarchPath);
        }

        if (cadet.MarchPath.Count == 0)
        {
            // A failed steering request never retries on its own.
            if (TryComp<NPCSteeringComponent>(uid, out var steering) && steering.Status == SteeringStatus.NoPath)
                StopMoving(uid);

            cadet.MarchGrid = null;
            GoTo(uid, comp, destination, 1f, true);
            return;
        }

        StopMoving(uid);
        cadet.MarchGrid = gridUid;
    }

    private void CadetStopMarch(SecurityCadetComponent cadet)
    {
        cadet.MarchGrid = null;
        cadet.MarchPath.Clear();
    }

    private void ApplyMarch(EntityUid uid, InputMoverComponent mover)
    {
        if (!TryComp<SecurityCadetComponent>(uid, out var cadet)
            || cadet.Mode is not (CadetMode.Escort or CadetMode.Release)
            || cadet.MarchGrid is not { } gridUid
            || HasComp<NPCSteeringComponent>(uid))
        {
            return;
        }

        var direction = Vector2.Zero;

        if (!_standing.IsDown(uid) && TryComp<MapGridComponent>(gridUid, out var grid))
        {
            var position = _transform.GetWorldPosition(uid);
            while (cadet.MarchPath.Count > 0)
            {
                var tile = cadet.MarchPath[0];
                var delta = _transform.ToMapCoordinates(_maps.GridTileToLocal(gridUid, grid, tile)).Position - position;

                if (delta.Length() < 0.2f)
                {
                    cadet.MarchPath.RemoveAt(0);
                    continue;
                }

                var waiting = false;
                foreach (var anchored in _maps.GetAnchoredEntities(gridUid, grid, tile))
                {
                    if (!TryComp<DoorComponent>(anchored, out var door) || door.State == DoorState.Open)
                        continue;

                    if (door.State == DoorState.Closed)
                        _door.TryOpen(anchored, door, uid);

                    waiting = true;
                }

                if (!waiting)
                    direction = (-_mover.GetParentGridAngle(mover)).RotateVec(Vector2.Normalize(delta));

                break;
            }
        }

        mover.CurTickSprintMovement = Vector2.Zero;
        mover.CurTickWalkMovement = direction;
        mover.LastInputTick = _timing.CurTick;
        mover.LastInputSubTick = ushort.MaxValue;

        var ev = new SpriteMoveEvent(direction != Vector2.Zero);
        RaiseLocalEvent(uid, ref ev);
    }

    private void ThinkCadetEscort(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender) || !TryComp<CadetPrisonerComponent>(cadet.Offender, out var prisoner))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;
        prisoner.Handler = uid;

        if (!IsCuffed(target))
        {
            RemComp<CadetPrisonerComponent>(target);

            if (HasComp<Robust.Shared.Player.ActorComponent>(target))
            {
                CadetRemember(target, now);
                StartPursuit(uid, comp, cadet, target, false, now);
                return;
            }

            CadetEnd(uid, comp, cadet, now);
            return;
        }

        if (!TryFindBrigZone(uid, CadetBrigZoneKind.Prison, out var zone, out _))
        {
            CadetFreePrisoner(uid, comp, cadet, target, prisoner, now);
            return;
        }

        if (!CadetEnsurePull(uid, comp, cadet, target, xform, now))
            return;

        var marker = Transform(zone).Coordinates;
        var markerPos = _transform.GetWorldPosition(zone);
        var arrived = (markerPos - _transform.GetWorldPosition(xform)).Length() <= 1.2f;

        if (!arrived && now <= cadet.ModeDeadline)
        {
            CadetMarch(uid, comp, cadet, marker, now);
            return;
        }

        StopMoving(uid);
        CadetStopPull(uid);
        CadetUncuff(uid, target);

        prisoner.Phase = PrisonerPhase.Serving;
        prisoner.Cuffed = false;
        prisoner.Cell = arrived ? marker : Transform(target).Coordinates;
        prisoner.Arrester = uid;
        prisoner.Handler = null;
        prisoner.OrphanSince = TimeSpan.Zero;
        prisoner.ReleaseAt = now + CadetJailTime;

        Say(uid, comp, "cadet-jailed", NameOf(target), force: true);
        CadetEnd(uid, comp, cadet, now);
    }

    // Comes back after the term: search the prison room, cuff, drag to the exit and let go.
    private void ThinkCadetRelease(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender) || !TryComp<CadetPrisonerComponent>(cadet.Offender, out var prisoner))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;
        prisoner.Handler = uid;

        if (!IsCuffed(target))
        {
            ThinkCadetRecapture(uid, comp, cadet, xform, target, prisoner, now);
            return;
        }

        if (prisoner.Phase == PrisonerPhase.Serving)
        {
            prisoner.Phase = PrisonerPhase.Transit;
            prisoner.Cuffed = true;
            cadet.ModeDeadline = now + TimeSpan.FromSeconds(150);
            Say(uid, comp, "cadet-release-start", NameOf(target), force: true);
        }

        if (!CadetEnsurePull(uid, comp, cadet, target, xform, now))
            return;

        if (!TryFindBrigZone(uid, CadetBrigZoneKind.Exit, out var exit, out _)
            || (_transform.GetWorldPosition(exit) - _transform.GetWorldPosition(xform)).Length() <= 1.5f
            || now > cadet.ModeDeadline)
        {
            CadetFreePrisoner(uid, comp, cadet, target, prisoner, now);
            return;
        }

        CadetMarch(uid, comp, cadet, Transform(exit).Coordinates, now);
    }

    private void ThinkCadetRecapture(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, EntityUid target, CadetPrisonerComponent prisoner, TimeSpan now)
    {
        if (prisoner.Cell is not { } cell)
        {
            CadetFreePrisoner(uid, comp, cadet, target, prisoner, now);
            return;
        }

        if (!cadet.Searched)
        {
            var cellPos = _transform.ToMapCoordinates(cell).Position;
            if ((cellPos - _transform.GetWorldPosition(xform)).Length() > 1.5f)
            {
                if (now > cadet.ModeDeadline)
                    CadetEnd(uid, comp, cadet, now);
                else
                    CadetMarch(uid, comp, cadet, cell, now);

                return;
            }

            StopMoving(uid);
            CadetStopMarch(cadet);

            if (!TryGetTile(cell, out var gridUid, out var grid, out var start)
                || !TryGetTile(Transform(target).Coordinates, out var targetGrid, out _, out var tile)
                || targetGrid != gridUid
                || !FloodRoom(uid, gridUid, grid, start).Contains(tile))
            {
                Say(uid, comp, "cadet-escaped", NameOf(target), force: true);
                CadetCondemn(target);
                CadetEnd(uid, comp, cadet, now);
                return;
            }

            cadet.Searched = true;
            cadet.CuffStarted = TimeSpan.Zero;
            cadet.ModeDeadline = now + TimeSpan.FromSeconds(45);
        }

        CadetStopMarch(cadet);

        // Dodging the cuffs for too long counts as an escape attempt.
        if (now > cadet.ModeDeadline)
        {
            CadetCondemn(target);
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var tx = Transform(target);
        if ((_transform.GetWorldPosition(tx) - _transform.GetWorldPosition(xform)).Length() > CadetCuffRange)
        {
            cadet.CuffStarted = TimeSpan.Zero;
            GoTo(uid, comp, tx.Coordinates, 1f, false);
            return;
        }

        StopMoving(uid);
        FaceToward(uid, target);

        if (cadet.CuffStarted != TimeSpan.Zero && now - cadet.CuffStarted <= TimeSpan.FromSeconds(8))
            return;

        if (CadetTakeCuffs(uid) is { } cuffs && _cuffs.TryCuffing(uid, target, cuffs))
            cadet.CuffStarted = now;
    }
}

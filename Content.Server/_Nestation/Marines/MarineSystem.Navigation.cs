// Nestation New City CC BY-NC 3.0
using System.Numerics;
using System.Threading;
using Content.Server._Nestation.Acv30;
using Content.Server.Destructible;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Nestation.Reactor;
using Content.Shared._Nestation.XenoHive;
using Content.Shared.Climbing.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Doors.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Storage.Components;
using Content.Shared.Tools.Components;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineSystem
{
    private static readonly SoundPathSpecifier CrowbarSound = new("/Audio/Items/crowbar.ogg");
    private readonly List<(Vector2 Pos, MapId Map)> _passages = new();
    private readonly List<(Vector2 Pos, MapId Map, TimeSpan Time)> _learned = new();
    private TimeSpan _nextPassageRefresh;

    private void CancelPath(MarineComponent comp)
    {
        if (comp.PathCts != null)
        {
            comp.PathCts.Cancel();
            comp.PathCts.Dispose();
            comp.PathCts = null;
        }

        comp.PathTask = null;
        comp.Waypoints.Clear();
        comp.WaypointIndex = 0;
        comp.PathGoal = null;
    }

    private void HarvestPathResult(EntityUid uid, MarineComponent comp, Vector2 pos)
    {
        if (comp.PathTask is not { } task || !task.IsCompleted)
            return;

        comp.PathTask = null;
        comp.Waypoints.Clear();
        comp.WaypointIndex = 0;

        if (!task.IsCompletedSuccessfully)
            return;

#pragma warning disable RA0004 // Safe non-blocking read: task.IsCompletedSuccessfully is verified above
        var result = task.Result;
#pragma warning restore RA0004
        if (result.Result is not (PathResult.Path or PathResult.PartialPath) || result.Path.Count == 0)
        {
            comp.LastPathFailed = true;
            return;
        }

        comp.LastPathFailed = false;

        for (var i = 0; i < result.Path.Count; i++)
        {
            var wp = _transform.ToMapCoordinates(result.Path[i].Coordinates).Position;
            if (comp.Waypoints.Count == 0 || (comp.Waypoints[^1] - wp).LengthSquared() > 0.25f)
                comp.Waypoints.Add(wp);
        }

        // Skip waypoints already right under our feet
        while (comp.WaypointIndex < comp.Waypoints.Count && (comp.Waypoints[comp.WaypointIndex] - pos).Length() < 0.85f)
            comp.WaypointIndex++;
    }

    private bool TryFindWalkableEndCoords(MapId map, Vector2 goal, out EntityCoordinates endCoords)
    {
        endCoords = default;
        if (!_maps.TryFindGridAt(map, goal, out var gridUid, out var grid))
            return false;

        var direct = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, goal));
        if (_pathfinding.GetPoly(direct) != null)
        {
            endCoords = direct;
            return true;
        }

        // Spiral-snap away from walls/tables/containers so A* never fails with endNode == null!
        for (var r = 1.0f; r <= 3.5f; r += 1.0f)
        {
            for (var i = 0; i < 8; i++)
            {
                var candWorld = goal + Angle.FromDegrees(i * 45f).ToWorldVec() * r;
                if (!_maps.TryFindGridAt(map, candWorld, out var cGridUid, out var cGrid))
                    continue;

                var candCoords = new EntityCoordinates(cGridUid, _maps.WorldToLocal(cGridUid, cGrid, candWorld));
                if (_pathfinding.GetPoly(candCoords) != null)
                {
                    endCoords = candCoords;
                    return true;
                }
            }
        }

        endCoords = direct;
        return true;
    }

    private Vector2 ResolvePathWaypoint(EntityUid uid, MarineComponent comp, Vector2 pos, Vector2 goal, MapId map, TimeSpan now)
    {
        var delta = goal - pos;
        var dist = delta.Length();

        if (dist < 2.2f)
        {
            comp.Waypoints.Clear();
            comp.WaypointIndex = 0;
            return goal;
        }

        var dir = delta / dist;

        // If direct unobstructed walk line exists (up to 16 tiles, no walls/closed doors), take it immediately!
        if (!Probe(map, pos, dir, MathF.Min(dist, 16f), uid, out _, out _))
        {
            comp.Waypoints.Clear();
            comp.WaypointIndex = 0;
            return goal;
        }

        // Request async A* path via upgraded Weighted A* + PartialPath (with Prying + Climbing + Smashing + Doors!)
        var goalShifted = comp.PathGoal == null || (comp.PathGoal.Value - goal).LengthSquared() > 9f;
        var needNewPath = comp.WaypointIndex >= comp.Waypoints.Count || goalShifted;

        if (needNewPath && comp.PathTask == null && now >= comp.NextPathRequest && _director.TryConsumePathBudget(now))
        {
            comp.NextPathRequest = now + TimeSpan.FromSeconds(1.35f);
            comp.PathGoal = goal;

            // If full long-range path failed previously (>32m away), stage an intermediate 24m sub-goal!
            var queryTarget = (comp.LastPathFailed && dist > 32f)
                ? pos + dir * 24f
                : goal;

            if (TryFindWalkableEndCoords(map, queryTarget, out var endCoords))
            {
                var startCoords = Transform(uid).Coordinates;

                comp.PathCts?.Cancel();
                comp.PathCts?.Dispose();
                comp.PathCts = new CancellationTokenSource();
                comp.PathTask = _pathfinding.GetPathSafe(
                    uid,
                    startCoords,
                    endCoords,
                    1.0f,
                    comp.PathCts.Token,
                    PathFlags.Interact | PathFlags.Access | PathFlags.Prying | PathFlags.Climbing | PathFlags.Smashing);
            }
        }

        // Follow existing A* waypoints with shoulder-aware string-pulling LOS shortcutting!
        if (comp.WaypointIndex < comp.Waypoints.Count)
        {
            while (comp.WaypointIndex < comp.Waypoints.Count
                   && (comp.Waypoints[comp.WaypointIndex] - pos).Length() < 1.05f)
            {
                comp.WaypointIndex++;
            }

            if (comp.WaypointIndex < comp.Waypoints.Count)
            {
                // String-pull ONLY across completely clear open tiles (never skip past a closed door we need to pry!)
                var bestIdx = comp.WaypointIndex;
                var maxLook = Math.Min(comp.Waypoints.Count - 1, comp.WaypointIndex + 5);
                for (var i = maxLook; i > comp.WaypointIndex; i--)
                {
                    var toWp = comp.Waypoints[i] - pos;
                    var len = toWp.Length();
                    if (len < 0.4f || !Probe(map, pos, toWp / len, len, uid, out _, out _))
                    {
                        bestIdx = i;
                        break;
                    }
                }

                comp.WaypointIndex = bestIdx;
                return comp.Waypoints[comp.WaypointIndex];
            }
        }

        // Fallback while async A* resolves: smart door/passage routing
        return RoutePoint(uid, pos, goal, map);
    }

    private void ApplyTacticalNavigation(
        EntityUid uid,
        MarineComponent comp,
        Vector2 pos,
        Vector2? goal,
        bool hasTarget,
        Vector2 targetPos,
        MapId map,
        TimeSpan now)
    {
        if (comp.Static)
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        // Lateral sidestep to clear a friendly blocking our firing lane!
        if (now < comp.SidestepUntil && comp.SidestepDir != Vector2.Zero && !comp.TacticalProne)
        {
            comp.Running = false;
            var stepGoal = pos + comp.SidestepDir * 1.4f;
            if (!Probe(map, pos, comp.SidestepDir, 1.1f, uid, out _, out _))
            {
                comp.MoveDir = comp.SidestepDir;
                return;
            }

            comp.SidestepUntil = TimeSpan.Zero;
        }

        // Holding still to build steady aim (FirefightSystem 0.6x cone bonus) or prone in overwatch!
        if (comp.TacticalProne || (comp.AimHoldStill && (goal == null || (goal.Value - pos).Length() < 1.8f)))
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        // Tactical dispersion (drop separation sharply in narrow 1-2 tile alleys so squads don't jam each other!)
        var sep = GetSeparation(uid, comp, pos, map);
        var sepWeight = comp.DraggingPatient
            ? 0.20f
            : comp.TacticalMode is MarineTacticalMode.InCover or MarineTacticalMode.PeekFire or MarineTacticalMode.MedicRescue or MarineTacticalMode.Ambush or MarineTacticalMode.GuardEmplacement
                ? 0.45f
                : 1.15f;

        if (goal is { } direct)
        {
            var navTarget = comp.TacticalMode is MarineTacticalMode.PeekFire or MarineTacticalMode.EvadeHazard
                ? direct
                : ResolvePathWaypoint(uid, comp, pos, direct, map, now);

            var moveDir = navTarget - pos;
            if (moveDir.LengthSquared() > 0.25f)
            {
                var fwd = Vector2.Normalize(moveDir);
                var side = new Vector2(-fwd.Y, fwd.X);
                var leftTight = Cast(null, map, pos, side, 1.5f, BlockMask, uid, out _, out _);
                var rightTight = Cast(null, map, pos, -side, 1.5f, BlockMask, uid, out _, out _);
                if (leftTight && rightTight)
                    sepWeight *= 0.2f;
            }

            Steer(uid, comp, pos, navTarget, sep * sepWeight, map, now);
            return;
        }

        comp.MoveDir = Vector2.Zero;

        // Don't let minor separation push an ambushing / overwatch / raising soldier out of position!
        if (comp.State != MarineState.Raise
            && !comp.AimHoldStill
            && comp.TacticalMode is not (MarineTacticalMode.Ambush or MarineTacticalMode.Overwatch or MarineTacticalMode.GuardEmplacement)
            && sep.LengthSquared() > 0.35f)
        {
            comp.MoveDir = Vector2.Normalize(sep);
        }
    }

    private void UpdateFacing(EntityUid uid, MarineComponent comp, Vector2 pos, bool hasTarget, Vector2 targetPos, TimeSpan now)
    {
        if (hasTarget)
        {
            var look = targetPos - pos;
            if (look.LengthSquared() > 0.001f)
                _transform.SetWorldRotation(uid, look.ToWorldAngle());
            return;
        }

        // Pre-aim at active suppression point, corner overwatch, player suppress order, or ambush lane!
        if (comp.SuppressPos is { } sup && now < comp.SuppressUntil)
        {
            var look = sup - pos;
            if (look.LengthSquared() > 0.01f)
                _transform.SetWorldRotation(uid, look.ToWorldAngle());
            return;
        }

        if (comp.OverwatchPos is { } ow && now < comp.OverwatchUntil && comp.TacticalMode == MarineTacticalMode.Overwatch)
        {
            var look = ow - pos;
            if (look.LengthSquared() > 0.01f)
                _transform.SetWorldRotation(uid, look.ToWorldAngle());
            return;
        }

        if (comp.CoverThreatPos is { } ct
            && comp.TacticalMode is MarineTacticalMode.InCover or MarineTacticalMode.PeekFire or MarineTacticalMode.BoundCover
                or MarineTacticalMode.Ambush or MarineTacticalMode.GuardEmplacement or MarineTacticalMode.PlayerHold)
        {
            var look = ct - pos;
            if (look.LengthSquared() > 0.01f)
                _transform.SetWorldRotation(uid, look.ToWorldAngle());
            return;
        }

        if (comp.ThreatOrigin is { } to && (now - comp.ThreatOriginTime).TotalSeconds < 4.0)
        {
            var look = to - pos;
            if (look.LengthSquared() > 0.01f)
                _transform.SetWorldRotation(uid, look.ToWorldAngle());
            return;
        }

        if (comp.MoveDir != Vector2.Zero && !comp.Static)
        {
            _transform.SetWorldRotation(uid, comp.MoveDir.ToWorldAngle());
            return;
        }

        // Raising/guarding flag: look outward from flagpole toward threats
        if (comp.Flag is { } flagUid && comp.State is MarineState.Raise or MarineState.Guard && Exists(flagUid))
        {
            var awayFromFlag = pos - _transform.GetWorldPosition(flagUid);
            if (awayFromFlag.LengthSquared() > 0.1f)
            {
                _transform.SetWorldRotation(uid, awayFromFlag.ToWorldAngle());
                return;
            }
        }

        // Stationary vigilance: periodically sweep sector left/right like a real sentry!
        if (now >= comp.NextSectorScan)
        {
            comp.NextSectorScan = now + TimeSpan.FromSeconds(_random.NextFloat(2.4f, 4.8f));
            var baseAngle = _transform.GetWorldRotation(uid);
            var deltaDeg = _random.NextFloat(-55f, 55f);
            _transform.SetWorldRotation(uid, baseAngle + Angle.FromDegrees(deltaDeg));
        }
    }

    private void RefreshPassages(TimeSpan now)
    {
        _passages.Clear();

        var doors = EntityQueryEnumerator<DoorComponent, TransformComponent>();
        while (doors.MoveNext(out var door, out _, out var xform))
        {
            if (HasComp<XenoOnlyDoorComponent>(door))
                continue;

            _passages.Add((_transform.GetWorldPosition(xform), xform.MapID));
        }

        _learned.RemoveAll(l => now - l.Time > TimeSpan.FromMinutes(6));

        foreach (var (learnedPos, learnedMap, _) in _learned)
            _passages.Add((learnedPos, learnedMap));
    }

    private void LearnPassage(Vector2 pos, MapId map, TimeSpan now)
    {
        foreach (var (existing, existingMap, _) in _learned)
        {
            if (existingMap == map && (existing - pos).LengthSquared() < 4f)
                return;
        }

        if (_learned.Count >= 150)
            _learned.RemoveAt(0);

        _learned.Add((pos, map, now));
    }

    private Vector2 RoutePoint(EntityUid uid, Vector2 pos, Vector2 goal, MapId map)
    {
        var delta = goal - pos;
        var dist = delta.Length();

        if (dist < 3f)
            return goal;

        var dir = delta / dist;
        if (!Cast(null, map, pos, dir, MathF.Min(dist, 25f), BlockMask, uid, out _, out _))
            return goal;

        var limit = dist * 2.5f;
        var candidates = new List<(float Score, Vector2 Pos)>();

        foreach (var (passage, passageMap) in _passages)
        {
            if (passageMap != map)
                continue;

            var d1 = (passage - pos).Length();
            if (d1 < 1.5f || d1 > 25f)
                continue;

            var score = d1 + (goal - passage).Length();
            if (score < limit)
                candidates.Add((score, passage));
        }

        candidates.Sort((a, b) => a.Score.CompareTo(b.Score));

        for (var i = 0; i < candidates.Count && i < 6; i++)
        {
            var toPassage = candidates[i].Pos - pos;
            var len = toPassage.Length() - 0.8f;

            if (len < 0.1f || !Cast(null, map, pos, toPassage / (len + 0.8f), len, BlockMask, uid, out _, out _))
                return candidates[i].Pos;
        }

        return goal;
    }

    private bool Far(MarineComponent comp, float dist)
    {
        var far = comp.Holding ? dist > 3.2f : dist > 2f;
        comp.Holding = !far;
        return far;
    }

    private static Vector2 PersonalOffset(EntityUid uid)
    {
        var angle = uid.Id * 2.39996f;
        var radius = 1f + (uid.Id % 5) * 0.25f;
        return new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
    }

    private Vector2 GetSeparation(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map)
    {
        var sep = Vector2.Zero;
        // Combat units spread slightly wider (2.4m) to avoid clumping in grenade/MG lanes!
        var radius = comp.Passive ? comp.SeparationRadius : MathF.Max(comp.SeparationRadius, 2.4f);
        var coords = new MapCoordinates(pos, map);

        foreach (var (other, _) in _lookup.GetEntitiesInRange<MarineComponent>(coords, radius, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other == uid || _mobState.IsDead(other))
                continue;

            var delta = pos - _transform.GetWorldPosition(other);
            var dist = delta.Length();

            if (dist < 0.05f)
            {
                sep += Angle.FromDegrees(_random.NextFloat(0f, 360f)).ToWorldVec();
                continue;
            }

            sep += delta / dist * ((radius - dist) / radius);
        }

        return sep;
    }

    private void Steer(EntityUid uid, MarineComponent comp, Vector2 pos, Vector2 goal, Vector2 sep, MapId map, TimeSpan now)
    {
        var to = goal - pos;
        var dist = to.Length();

        if (dist < 0.3f)
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        var want = to / dist;

        if (now < comp.EscapeUntil)
            want = comp.EscapeDir;

        if (sep != Vector2.Zero)
        {
            var mixed = want + sep;
            if (mixed.LengthSquared() > 0.01f)
                want = Vector2.Normalize(mixed);
        }

        var reach = MathF.Min(Lookahead, MathF.Max(dist, 0.8f));

        // If currently climbing across a table/barricade, walk straight off it without re-triggering climb or blocking!
        var isClimbing = TryComp<ClimbingComponent>(uid, out var selfClimb) && (selfClimb.IsClimbing || selfClimb.NextTransition != null);

        if (!Probe(map, pos, want, reach, uid, out var straight, out var straightHit))
        {
            comp.MoveDir = want;
            comp.CommitDir = want;

            if (comp.AvoidSide != 0)
                LearnPassage(pos, map, now);

            comp.AvoidSide = 0;
            return;
        }

        // CRITICAL DOOR-APPROACH FIX: If straightHit is an openable/pryable closed door right along our path,
        // walk STRAIGHT up to the door instead of swerving 75° sideways into the wall!
        if (!isClimbing && Exists(straightHit) && IsDoorApproachable(comp, straightHit, now))
        {
            if (straight < 1.55f)
            {
                if (TryClearObstacle(uid, comp, straightHit, pos, map, now))
                {
                    comp.MoveDir = Vector2.Zero;
                    return;
                }
            }
            else
            {
                comp.MoveDir = want;
                comp.CommitDir = want;
                return;
            }
        }

        if (!isClimbing && straight < 1.55f && TryClearObstacle(uid, comp, straightHit, pos, map, now))
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        if (now >= comp.AvoidUntil || comp.AvoidSide == 0)
        {
            var left = Cast(null, map, pos, Angle.FromDegrees(60f).RotateVec(want), Lookahead, BlockMask, uid, out var leftDist, out _) ? leftDist : Lookahead;
            var right = Cast(null, map, pos, Angle.FromDegrees(-60f).RotateVec(want), Lookahead, BlockMask, uid, out var rightDist, out _) ? rightDist : Lookahead;

            comp.AvoidSide = left > right ? 1 : right > left ? -1 : (_random.Prob(0.5f) ? 1 : -1);
            comp.AvoidUntil = now + TimeSpan.FromSeconds(3.0);
        }

        var best = Vector2.Zero;
        var bestScore = float.MinValue;
        var bestClear = 0f;

        foreach (var angle in FanAngles)
        {
            var rotation = Angle.FromDegrees(angle);
            var dir = rotation.RotateVec(want);
            var clear = Cast(null, map, pos, dir, Lookahead, BlockMask, uid, out var d2, out _) ? d2 : Lookahead;

            var score = clear / Lookahead + MathF.Cos(MathHelper.DegreesToRadians(angle)) * 1.4f;

            if (comp.CommitDir != Vector2.Zero)
                score += Vector2.Dot(dir, comp.CommitDir) * 0.55f;

            if (comp.AvoidSide != 0 && MathF.Abs(angle) >= 22f && MathF.Abs(angle) < 160f)
                score += MathF.Sign(angle) == comp.AvoidSide ? 0.9f : -0.4f;

            if (score > bestScore)
            {
                bestScore = score;
                best = dir;
                bestClear = clear;
            }
        }

        if (bestClear < 0.7f)
        {
            comp.MoveDir = Vector2.Zero;
            comp.EscapeDir = Angle.FromDegrees(_random.Pick(new[] { 90f, -90f, 135f, -135f })).RotateVec(want);
            comp.EscapeUntil = now + TimeSpan.FromSeconds(_random.NextFloat(0.6f, 1.2f));
            return;
        }

        comp.MoveDir = best;
        comp.CommitDir = best;
    }

    private bool IsDoorApproachable(MarineComponent comp, EntityUid ent, TimeSpan now)
    {
        if (!TryComp<DoorComponent>(ent, out var door) || door.State != DoorState.Closed)
            return false;

        if (HasComp<XenoOnlyDoorComponent>(ent))
            return false;

        if (comp.BlockedDoors.TryGetValue(ent, out var blockedUntil) && now < blockedUntil)
            return false;

        var bolted = TryComp<DoorBoltComponent>(ent, out var bolts) && bolts.BoltsDown;
        var welded = TryComp<WeldableComponent>(ent, out var weld) && weld.IsWelded;
        return !bolted && !welded;
    }

    private bool BeginDoorPry(EntityUid uid, MarineComponent comp, EntityUid doorUid, TimeSpan now)
    {
        if (comp.PryingDoor == doorUid)
            return true;

        if (comp.BlockedDoors.TryGetValue(doorUid, out var blockedUntil) && now < blockedUntil)
            return false;

        var prySecs = comp.TacticalRole == MarineRole.Engineer ? 0.60f : 0.95f;
        comp.PryingDoor = doorUid;
        comp.PryFinishAt = now + TimeSpan.FromSeconds(prySecs);
        comp.MoveDir = Vector2.Zero;
        FacePoint(uid, _transform.GetWorldPosition(doorUid));

        _audio.PlayPvs(CrowbarSound, doorUid, AudioParams.Default.WithVolume(-2f));
        _popup.PopupEntity("Отжимает шлюз ломом...", uid, PopupType.Small);
        _director.TrySayTactical(uid, comp, TacticalCommsKind.PryingDoor, _transform.GetWorldPosition(doorUid), now);
        return true;
    }

    private bool UpdateDoorPrying(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        if (comp.PryingDoor is not { } doorUid)
            return false;

        if (!Exists(doorUid) || !TryComp<DoorComponent>(doorUid, out var door) || door.State != DoorState.Closed)
        {
            comp.PryingDoor = null;
            return false;
        }

        // Abort prying if an enemy jumps right into our face (<3.5m)
        if (comp.Target is { } t && Exists(t) && (_transform.GetWorldPosition(t) - pos).Length() < 3.5f)
        {
            comp.PryingDoor = null;
            return false;
        }

        var doorPos = _transform.GetWorldPosition(doorUid);
        if ((doorPos - pos).Length() > 2.25f)
        {
            comp.PryingDoor = null;
            return false;
        }

        comp.MoveDir = Vector2.Zero;
        FacePoint(uid, doorPos);

        if (now < comp.PryFinishAt)
            return true;

        comp.PryingDoor = null;

        var bolted = TryComp<DoorBoltComponent>(doorUid, out var bolts) && bolts.BoltsDown;
        var welded = TryComp<WeldableComponent>(doorUid, out var weld) && weld.IsWelded;

        if (bolted || welded)
        {
            comp.BlockedDoors[doorUid] = now + TimeSpan.FromSeconds(10);
            CancelPath(comp);
            comp.NextPathRequest = now;
            return false;
        }

        // Successfully pried the unpowered / locked airlock open with our crowbar!
        _audio.PlayPvs(CrowbarSound, doorUid, AudioParams.Default.WithVolume(-1f));
        _door.StartOpening(doorUid, door, uid, predicted: false);
        comp.NextOpen = now + TimeSpan.FromSeconds(0.45);
        comp.StuckCount = 0;
        return false;
    }

    private bool TryClearObstacle(EntityUid uid, MarineComponent comp, EntityUid hit, Vector2 pos, MapId map, TimeSpan now)
    {
        if (!Exists(hit))
            return false;

        // 1. Open powered doors, OR pry unpowered/closed airlocks with our Crowbar, OR C4/detour bolted doors!
        if (TryComp<DoorComponent>(hit, out var door))
        {
            if (door.State == DoorState.Closed && now >= comp.NextOpen)
            {
                if (HasComp<XenoOnlyDoorComponent>(hit))
                    return false;

                if (comp.BlockedDoors.TryGetValue(hit, out var blockedUntil) && now < blockedUntil)
                    return false;

                comp.NextOpen = now + TimeSpan.FromSeconds(0.4);
                if (_door.TryOpen(hit, door, uid, quiet: true))
                    return true;

                // Powered open failed (e.g. unpowered airlock or access-denied door)!
                var bolted = TryComp<DoorBoltComponent>(hit, out var bolts) && bolts.BoltsDown;
                var welded = TryComp<WeldableComponent>(hit, out var weld) && weld.IsWelded;
                var powered = _powerReceiver.IsPowered(hit);

                // Unpowered & unbolted/unwelded airlocks -> ALWAYS pry open with Crowbar!
                // Combat troops can also force unbolted non-high-security doors when no power or emergency breach.
                if (!bolted && !welded && (!powered || !comp.Passive))
                {
                    if (BeginDoorPry(uid, comp, hit, now))
                        return true;
                }

                // Bolted / welded door -> try C4 breach below, or blacklist for 10s so A* routes around!
                if (bolted || welded)
                {
                    if (comp.Passive || comp.BreachChargesLeft <= 0)
                    {
                        comp.BlockedDoors[hit] = now + TimeSpan.FromSeconds(10);
                        CancelPath(comp);
                        comp.NextPathRequest = now;
                        return false;
                    }
                }
            }
        }

        // 2. Open closed lockers / crates
        if (TryComp<EntityStorageComponent>(hit, out var storage) && !storage.Open && now >= comp.NextOpen)
        {
            comp.NextOpen = now + TimeSpan.FromSeconds(0.5);
            return _storage.TryOpenStorage(uid, hit, true);
        }

        // 3. Vault effortlessly over Climbable barricades, sandbags, railings, and tables — ONLY if safe & NOT already climbing!
        if (!comp.Passive && !comp.Static && now >= comp.NextClimbAt
            && (!TryComp<ClimbingComponent>(uid, out var climbing) || (!climbing.IsClimbing && climbing.NextTransition == null))
            && CanSafelyClimb(hit, out var climbable))
        {
            comp.NextClimbAt = now + TimeSpan.FromSeconds(1.2);
            _climb.Climb(uid, uid, hit, silent: true, comp: climbable);
            return false; // Keep moving forward seamlessly over the barricade!
        }

        // 4. Smash or BLOW OPEN heavy blocking obstacles (ShippingContainers, BarricadeBlock, OreBoxes, Windows, locked doors!)
        if (!comp.Passive && !comp.Static && IsBreachableObstacle(hit))
        {
            if (comp.BlockedByObstacle != hit)
            {
                comp.BlockedByObstacle = hit;
                comp.BlockedSince = now;
            }

            var protoId = MetaData(hit).EntityPrototype?.ID ?? string.Empty;
            var isLightBarrier = protoId.Contains("Window", StringComparison.OrdinalIgnoreCase)
                                 || protoId.Contains("Windoor", StringComparison.OrdinalIgnoreCase)
                                 || protoId.Contains("Crate", StringComparison.OrdinalIgnoreCase)
                                 || protoId.Contains("OreBox", StringComparison.OrdinalIgnoreCase)
                                 || protoId.Contains("Fence", StringComparison.OrdinalIgnoreCase)
                                 || (protoId.Contains("Barricade", StringComparison.OrdinalIgnoreCase) && !protoId.Contains("Block", StringComparison.OrdinalIgnoreCase));

            var blockedSec = (now - comp.BlockedSince).TotalSeconds;

            // Smash fragile barriers (windows, crates, wooden barricades, fences) immediately in stride!
            if (isLightBarrier && now >= comp.NextOpen && TryComp<DamageableComponent>(hit, out var lightDmg))
            {
                comp.NextOpen = now + TimeSpan.FromSeconds(0.35);
                var bash = new DamageSpecifier();
                bash.DamageDict["Structural"] = FixedPoint2.New(120f);
                bash.DamageDict["Blunt"] = FixedPoint2.New(80f);
                _damageable.TryChangeDamage((hit, lightDmg), bash, ignoreResistances: true, interruptsDoAfters: false);
                _audio.PlayPvs(new SoundPathSpecifier("/Audio/Weapons/smash.ogg"), hit, AudioParams.Default.WithVolume(-2f));
                return true;
            }

            // Plant real C4 Breaching Charge on heavy roadblocks (ShippingContainer, BarricadeBlock, locked doors, obstructing walls)!
            var isContainerOrHeavyBlock = protoId.Contains("Container", StringComparison.OrdinalIgnoreCase)
                                          || protoId.Contains("BarricadeBlock", StringComparison.OrdinalIgnoreCase)
                                          || HasComp<DoorComponent>(hit);

            var readyToBreach = isContainerOrHeavyBlock
                ? (blockedSec >= 0.45 || comp.StuckCount >= 1)
                : (blockedSec >= 1.6 && comp.StuckCount >= 2);

            if (readyToBreach && comp.BreachChargesLeft > 0 && now >= comp.NextBreachAt)
            {
                var hitPos = _transform.GetWorldPosition(hit);
                if (_director.TryPlantBreachCharge(uid, comp, hit, hitPos, map, now))
                {
                    comp.BreachChargesLeft = Math.Max(0, comp.BreachChargesLeft - 1);
                    comp.NextBreachAt = now + TimeSpan.FromSeconds(14f);
                    comp.BlockedByObstacle = null;
                    comp.StuckCount = 0;
                    return true;
                }
            }
        }

        return false;
    }

    private bool CanSafelyClimb(EntityUid ent, out ClimbableComponent climbable)
    {
        climbable = default!;
        if (HasComp<MarineSandbagComponent>(ent)
            || !TryComp<ClimbableComponent>(ent, out var c)
            || !c.Vaultable)
        {
            return false;
        }

        // Only climb objects whose hard fixtures match ClimbSystem's ClimbingCollisionGroup (TableLayer | LowImpassable)
        // so bots can NEVER get physically trapped inside MidImpassable / HighImpassable / WallLayer objects!
        if (TryComp<FixturesComponent>(ent, out var fixtures))
        {
            const int trapMask = (int) (CollisionGroup.MidImpassable | CollisionGroup.HighImpassable | CollisionGroup.WallLayer);
            foreach (var fixture in fixtures.Fixtures.Values)
            {
                if (fixture.Hard && (fixture.CollisionLayer & trapMask) != 0)
                    return false;
            }
        }

        climbable = c;
        return true;
    }

    private bool IsBreachableObstacle(EntityUid hit)
    {
        if (!HasComp<DestructibleComponent>(hit) || !HasComp<DamageableComponent>(hit))
            return false;

        if (HasComp<MobStateComponent>(hit)
            || HasComp<MarineFlagpoleComponent>(hit)
            || HasComp<MarineMissionConsoleComponent>(hit)
            || HasComp<MarineSupplyLiftComponent>(hit)
            || HasComp<MarineSupplyConsoleComponent>(hit)
            || HasComp<NestationReactorCoreComponent>(hit)
            || HasComp<Acv30VehicleComponent>(hit)
            || HasComp<MarineSandbagComponent>(hit))
        {
            return false;
        }

        return true;
    }

    private void CheckStuckAndOscillation(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        // Track oscillation (walking back and forth around an awkward corner)
        comp.OscDist += (pos - comp.OscLast).Length();
        comp.OscLast = pos;

        if (comp.MoveDir == Vector2.Zero)
        {
            comp.OscAnchor = pos;
            comp.OscDist = 0f;
            comp.OscSince = now;
        }
        else if ((now - comp.OscSince).TotalSeconds >= 4.5)
        {
            var netProgress = (pos - comp.OscAnchor).Length();
            if (comp.OscDist > 4.2f && netProgress < 2.2f)
            {
                // Stuck oscillating! Force fresh A* path and break deadlock immediately!
                CancelPath(comp);
                comp.NextPathRequest = now;
                comp.AvoidSide = -comp.AvoidSide;
                comp.FlankPoint = null;
                comp.EscapeDir = Angle.FromDegrees(_random.NextFloat(0f, 360f)).ToWorldVec();
                comp.EscapeUntil = now + TimeSpan.FromSeconds(0.95f);
            }

            comp.OscAnchor = pos;
            comp.OscDist = 0f;
            comp.OscSince = now;
        }

        CheckStuck(uid, comp, pos, map, now);
    }

    private void CheckStuck(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        if (now < comp.NextStuckCheck)
            return;

        comp.NextStuckCheck = now + TimeSpan.FromSeconds(0.55);

        var moved = (pos - comp.LastPos).Length();
        comp.LastPos = pos;

        if (comp.MoveDir == Vector2.Zero || moved >= 0.30f)
        {
            comp.StuckCount = 0;
            return;
        }

        comp.StuckCount++;

        var dir = comp.MoveDir;
        var side = _random.Prob(0.5f) ? 90f : -90f;
        comp.EscapeDir = Angle.FromDegrees(side + _random.NextFloat(-30f, 30f)).RotateVec(dir);
        comp.EscapeUntil = now + TimeSpan.FromSeconds(_random.NextFloat(0.6f, 1.1f));
        comp.CommitDir = Vector2.Zero;

        // Immediately clear any adjacent doors (normal open OR crowbar pry!), climbables, containers, or barricades!
        var coords = new MapCoordinates(pos, map);
        foreach (var (ent, door) in _lookup.GetEntitiesInRange<DoorComponent>(coords, 1.85f, LookupFlags.Static))
        {
            if (door.State != DoorState.Closed || HasComp<XenoOnlyDoorComponent>(ent))
                continue;

            if (_door.TryOpen(ent, door, uid, quiet: true))
            {
                comp.StuckCount = 0;
                return;
            }

            var bolted = TryComp<DoorBoltComponent>(ent, out var bolts) && bolts.BoltsDown;
            var welded = TryComp<WeldableComponent>(ent, out var weld) && weld.IsWelded;
            if (!bolted && !welded && (!comp.Passive || !_powerReceiver.IsPowered(ent)))
            {
                if (BeginDoorPry(uid, comp, ent, now))
                {
                    comp.StuckCount = 0;
                    return;
                }
            }
        }

        foreach (var (ent, storage) in _lookup.GetEntitiesInRange<EntityStorageComponent>(coords, 1.8f, LookupFlags.Static | LookupFlags.Dynamic))
        {
            if (!storage.Open)
                _storage.TryOpenStorage(uid, ent, true);
        }

        if (!comp.Passive && !comp.Static)
        {
            var alreadyClimbing = TryComp<ClimbingComponent>(uid, out var climbing)
                                  && (climbing.IsClimbing || climbing.NextTransition != null);

            if (!alreadyClimbing && now >= comp.NextClimbAt)
            {
                foreach (var (ent, _) in _lookup.GetEntitiesInRange<ClimbableComponent>(coords, 1.55f, LookupFlags.Static | LookupFlags.Dynamic))
                {
                    if (CanSafelyClimb(ent, out var climbable))
                    {
                        comp.NextClimbAt = now + TimeSpan.FromSeconds(1.2);
                        _climb.Climb(uid, uid, ent, silent: true, comp: climbable);
                        break;
                    }
                }
            }

            // If still pinned against a heavy destructible obstacle (ShippingContainer / BarricadeBlock / Wall), blow it open!
            if (comp.StuckCount >= 2 && comp.BreachChargesLeft > 0 && now >= comp.NextBreachAt)
            {
                foreach (var (ent, _) in _lookup.GetEntitiesInRange<DestructibleComponent>(coords, 2.3f, LookupFlags.Static | LookupFlags.Dynamic))
                {
                    if (!IsBreachableObstacle(ent))
                        continue;

                    var entPos = _transform.GetWorldPosition(ent);
                    var toEnt = entPos - pos;
                    if (toEnt.LengthSquared() > 0.01f && Vector2.Dot(Vector2.Normalize(toEnt), dir) < 0.1f)
                        continue;

                    if (_director.TryPlantBreachCharge(uid, comp, ent, entPos, map, now))
                    {
                        comp.BreachChargesLeft = Math.Max(0, comp.BreachChargesLeft - 1);
                        comp.NextBreachAt = now + TimeSpan.FromSeconds(14f);
                        comp.StuckCount = 0;
                        return;
                    }
                }
            }
        }

        if (comp.StuckCount >= 3)
        {
            comp.StuckCount = 0;
            CancelPath(comp);
            comp.NextPathRequest = now;
            comp.TacticalCoverPos = null;
            comp.EscapeDir = Angle.FromDegrees(_random.NextFloat(0f, 360f)).ToWorldVec();
            comp.EscapeUntil = now + TimeSpan.FromSeconds(1.2);
        }
    }

    private bool Probe(MapId map, Vector2 pos, Vector2 dir, float len, EntityUid self, out float dist, out EntityUid hit)
    {
        dist = float.MaxValue;
        hit = default;
        var found = false;
        var side = new Vector2(-dir.Y, dir.X) * SideOffset;

        for (var i = -1; i <= 1; i++)
        {
            var origin = pos + side * i;
            if (Cast(null, map, origin, dir, len, BlockMask, self, out var d, out var h) && d < dist)
            {
                dist = d;
                hit = h;
                found = true;
            }
        }

        return found;
    }

    private bool Cast(HashSet<EntityUid>? skip, MapId map, Vector2 from, Vector2 dir, float len, int mask, EntityUid self, out float dist, out EntityUid hit)
    {
        dist = len;
        hit = default;

        if (len < 0.05f)
            return false;

        var found = false;
        var selfClimbing = mask == BlockMask
                           && TryComp<ClimbingComponent>(self, out var selfClimbComp)
                           && (selfClimbComp.IsClimbing || selfClimbComp.NextTransition != null);
        var ray = new CollisionRay(from, dir, mask);
        foreach (var result in _physics.IntersectRay(map, ray, len, self, false))
        {
            var entity = result.HitEntity;

            if (HasComp<MobStateComponent>(entity))
                continue;

            // FIX TABLE/BARRICADE STUCK BUG: while climbing on top of a table/barricade, do NOT ray-block on Climbables!
            if (selfClimbing && HasComp<ClimbableComponent>(entity))
                continue;

            if (skip != null && skip.Contains(entity))
                continue;

            if (TryComp<DoorComponent>(entity, out var door) && door.State == DoorState.Open)
                continue;

            if (TryComp<EntityStorageComponent>(entity, out var storage) && storage.Open)
                continue;

            if (found && result.Distance >= dist)
                continue;

            found = true;
            dist = result.Distance;
            hit = entity;
        }

        return found;
    }
}

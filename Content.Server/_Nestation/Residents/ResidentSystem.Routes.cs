// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    [Dependency] private SharedDoAfterSystem _doAfter = default!;

    private sealed class WaypointInfo
    {
        public EntityUid Uid;
        public ResidentWaypointComponent Comp = default!;
        public Vector2 Pos;
        public MapId Map;
        public string Area = string.Empty;
    }

    private readonly List<WaypointInfo> _waypoints = new();
    private TimeSpan _nextWaypointRefresh;

    private static readonly Vector2[] CardinalDirs =
    {
        new(1f, 0f),
        new(-1f, 0f),
        new(0f, 1f),
        new(0f, -1f),
    };

    private static readonly string[] IdleIds =
    {
        "idle-generic", "idle-bored", "idle-hum", "yawn", "look-around", "check-pocket", "nothing-to-do",
    };

    private void RefreshWaypoints(TimeSpan now)
    {
        if (now < _nextWaypointRefresh)
            return;

        _nextWaypointRefresh = now + TimeSpan.FromSeconds(5);
        _waypoints.Clear();

        var query = EntityQueryEnumerator<ResidentWaypointComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var waypoint, out var xform))
        {
            var pos = _transform.GetWorldPosition(xform);
            var area = waypoint.Area == "auto" ? DetectArea(xform.MapID, pos) : waypoint.Area;

            _waypoints.Add(new WaypointInfo
            {
                Uid = uid,
                Comp = waypoint,
                Pos = pos,
                Map = xform.MapID,
                Area = area == string.Empty ? "hallway" : area,
            });
        }
    }

    private bool IsObstacleBusy(EntityUid uid)
    {
        return TryComp<NPCSteeringComponent>(uid, out var steering)
            && steering.DoAfterId is { } id
            && _doAfter.GetStatus(id) == DoAfterStatus.Running;
    }

    private string AreaAt(MapId map, Vector2 pos)
    {
        var detected = DetectArea(map, pos);
        if (detected != string.Empty)
            return detected;

        var best = string.Empty;
        var bestDist = 14f;

        foreach (var info in _waypoints)
        {
            if (info.Map != map)
                continue;

            var dist = (info.Pos - pos).Length();
            if (dist >= bestDist)
                continue;

            bestDist = dist;
            best = info.Area;
        }

        return best;
    }

    private bool TryResolveFloor(MapId map, Vector2 pos, out EntityCoordinates coords)
    {
        coords = default;

        if (!_maps.TryFindGridAt(map, pos, out var gridUid, out var grid))
            return false;

        var candidate = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, pos));
        if (!_turf.TryGetTileRef(candidate, out var tile) || tile.Value.Tile.IsEmpty)
            return false;

        if (_turf.IsTileBlocked(tile.Value, CollisionGroup.MobMask))
            return false;

        coords = candidate;
        return true;
    }

    private bool TryResolveNear(MapId map, Vector2 pos, out EntityCoordinates coords)
    {
        if (TryResolveFloor(map, pos, out coords))
            return true;

        foreach (var dir in CardinalDirs)
        {
            if (TryResolveFloor(map, pos + dir, out coords))
                return true;
        }

        foreach (var dir in CardinalDirs)
        {
            if (TryResolveFloor(map, pos + dir * 2f, out coords))
                return true;
        }

        coords = default;
        return false;
    }

    private bool TryPickNearbyPoint(EntityUid uid, float radius, out EntityCoordinates coords)
    {
        var map = _transform.GetMapCoordinates(uid);
        for (var i = 0; i < 12; i++)
        {
            var offset = _random.NextVector2(radius);
            if (offset.Length() < 2f)
                continue;

            if (TryResolveFloor(map.MapId, map.Position + offset, out coords))
                return true;
        }

        coords = default;
        return false;
    }

    private bool TryFindWallSpot(EntityUid uid, float radius, out EntityCoordinates coords, out Vector2 face)
    {
        var map = _transform.GetMapCoordinates(uid);
        for (var i = 0; i < 16; i++)
        {
            var pos = map.Position + _random.NextVector2(radius);
            if (!TryResolveFloor(map.MapId, pos, out coords) || !_turf.TryGetTileRef(coords, out var tile))
                continue;

            foreach (var dir in CardinalDirs)
            {
                var neighbor = tile.Value.GridIndices + new Vector2i((int) dir.X, (int) dir.Y);
                if (!_turf.IsTileBlocked(tile.Value.GridUid, neighbor, CollisionGroup.Impassable))
                    continue;

                face = dir;
                return true;
            }
        }

        coords = default;
        face = default;
        return false;
    }

    private bool CheckStuck(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(xform);

        if (now < comp.VaultUntil || IsObstacleBusy(uid))
        {
            comp.LastPos = pos;
            comp.LastMoved = now;
            return false;
        }

        if (comp.LastPos is not { } last || (pos - last).LengthSquared() > 0.12f)
        {
            comp.LastPos = pos;
            comp.LastMoved = now;
            comp.StuckLevel = 0;
            return false;
        }

        return now - comp.LastMoved > TimeSpan.FromSeconds(3.5);
    }

    private void MarkBad(ResidentComponent comp, EntityUid entity, float seconds)
    {
        comp.BadEntities[entity] = _timing.CurTime + TimeSpan.FromSeconds(seconds);
    }

    private bool IsBad(ResidentComponent comp, EntityUid entity)
    {
        return comp.BadEntities.TryGetValue(entity, out var until) && until > _timing.CurTime;
    }

    private WaypointInfo? FindWaypoint(EntityUid uid)
    {
        foreach (var info in _waypoints)
        {
            if (info.Uid == uid)
                return info;
        }

        return null;
    }

    private void ThinkRoutine(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (TryAvoidShockedDoor(uid, comp, xform, now))
            return;

        if (TryHandleDeadDoor(uid, comp, xform, now))
            return;

        switch (comp.State)
        {
            case ResidentState.Travel:
                ThinkTravel(uid, comp, xform, now);
                break;
            case ResidentState.Dwell:
                ThinkDwell(uid, comp, xform, now);
                break;
            default:
                ChooseNext(uid, comp, xform, now);
                break;
        }
    }

    private float CrowdAt(Vector2 pos, List<Vector2> residents)
    {
        var count = 0;
        foreach (var other in residents)
        {
            if ((other - pos).LengthSquared() < 25f)
                count++;
        }

        return count;
    }

    private WaypointInfo? WeightedPick(List<(WaypointInfo Info, float Weight)> list)
    {
        var total = 0f;
        foreach (var (_, weight) in list)
            total += weight;

        if (total <= 0f)
            return null;

        var roll = _random.NextFloat(0f, total);
        foreach (var (info, weight) in list)
        {
            roll -= weight;
            if (roll <= 0f)
                return info;
        }

        return list[^1].Info;
    }

    private const float RouteHopRange = 18f;
    private const float RouteHopChance = 0.35f;

    private static bool SeekingCure(ResidentComponent comp, TimeSpan now)
    {
        return comp.Infected && comp.SeeksCure && now >= comp.MedbayBlockedUntil;
    }

    private WaypointInfo? PickNeedWaypoint(EntityUid uid, ResidentComponent comp, TransformComponent xform, Vector2 pos, List<Vector2> residents, TimeSpan now)
    {
        var hp = HealthFraction(uid);
        string? need = null;
        string phrase = string.Empty;

        if (hp < 0.75f || SeekingCure(comp, now))
        {
            need = "medbay";
            phrase = "nav-need-medbay";
        }
        else if (comp.HungerRatio < 0.45f || comp.ThirstRatio < 0.45f)
        {
            need = _random.Prob(0.5f) ? "kitchen" : "bar";
            phrase = need == "kitchen" ? "nav-need-kitchen" : "nav-need-bar";
        }
        else if ((comp.Traits.HasFlag(ResidentTrait.Drinker) && now >= comp.NextDrink && !comp.ZombieAware) && _random.Prob(0.6f))
        {
            need = "bar";
            phrase = "nav-need-bar";
        }

        if (need == "medbay" && now < comp.MedbayBlockedUntil)
            need = null;

        if (need == null || comp.Area == need)
            return null;

        var list = new List<(WaypointInfo, float)>();
        foreach (var info in _waypoints)
        {
            if (info.Map != xform.MapID || (info.Area != need && info.Comp.Route != need) || IsBad(comp, info.Uid))
                continue;

            var dist = (info.Pos - pos).Length();
            list.Add((info, 1f / ((1f + dist / 30f) * (1f + 0.5f * CrowdAt(info.Pos, residents)))));
        }

        var pick = WeightedPick(list);
        if (pick == null)
            return null;

        comp.NeedDetour = true;
        comp.NeedArea = need;
        Say(uid, comp, phrase);
        return pick;
    }

    private WaypointInfo? PickWaypoint(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(xform);
        comp.NeedDetour = false;

        var residents = new List<Vector2>();
        var residentQuery = EntityQueryEnumerator<ResidentComponent, TransformComponent>();
        while (residentQuery.MoveNext(out var other, out _, out var otherXform))
        {
            if (other != uid && otherXform.MapID == xform.MapID)
                residents.Add(_transform.GetWorldPosition(otherXform));
        }

        var need = PickNeedWaypoint(uid, comp, xform, pos, residents, now);
        if (need != null)
            return need;

        var airOk = AirPressure(uid) >= AirSafe;
        var scored = new List<(WaypointInfo Info, float Weight)>();
        var hops = new List<(WaypointInfo Info, float Weight)>();
        foreach (var info in _waypoints)
        {
            if (info.Map != xform.MapID || IsBad(comp, info.Uid) || (airOk && WaypointAirless(info.Uid, now)))
                continue;

            var dist = (info.Pos - pos).Length();

            if (info.Comp.Route != comp.Route)
            {
                if (info.Comp.Open && !comp.ZombieAware && dist <= RouteHopRange && !comp.RecentWaypoints.Contains(info.Uid))
                    hops.Add((info, 1f / (1f + 0.6f * CrowdAt(info.Pos, residents))));

                continue;
            }

            var weight = JourneyWeight(dist) * (info.Area != comp.Area ? 2.5f : 1f);

            if (comp.AvoidAreas.TryGetValue(info.Area, out var until) && until > now)
                weight *= 0.12f;

            if (comp.ZombieAware)
            {
                var recentZombies = comp.ZombieAreas.TryGetValue(info.Area, out var seen) && now - seen < TimeSpan.FromMinutes(10);
                if (comp.Mode == SurvivalMode.Scout)
                    weight *= recentZombies ? 3f : 1f;
                else if (recentZombies)
                    weight *= 0.05f;
            }

            weight /= 1f + 0.6f * CrowdAt(info.Pos, residents);
            weight *= MathF.Pow(0.5f, comp.FailedGoals.GetValueOrDefault(info.Uid));

            if (comp.RecentWaypoints.Contains(info.Uid))
                weight *= 0.4f;

            if (weight > 0.001f)
                scored.Add((info, weight));
        }

        if (hops.Count > 0 && (scored.Count == 0 || _random.Prob(RouteHopChance)))
        {
            var hop = WeightedPick(hops);
            if (hop != null)
                return hop;
        }

        if (scored.Count == 0)
            return null;

        if (comp.Shuffle)
            return WeightedPick(scored);

        var orders = new SortedSet<int>();
        foreach (var (info, _) in scored)
            orders.Add(info.Comp.Order);

        var sequence = new List<int>();
        foreach (var order in orders)
        {
            if (order > comp.RouteOrder)
                sequence.Add(order);
        }

        foreach (var order in orders)
        {
            if (order <= comp.RouteOrder)
                sequence.Add(order);
        }

        foreach (var order in sequence)
        {
            var group = scored.FindAll(entry => entry.Info.Comp.Order == order);
            var total = 0f;
            foreach (var (_, weight) in group)
                total += weight;

            if (total < 0.02f)
                continue;

            return WeightedPick(group);
        }

        return WeightedPick(scored);
    }

    private bool BeginTravel(EntityUid uid, ResidentComponent comp, WaypointInfo info, TimeSpan now)
    {
        if (!TryResolveNear(info.Map, info.Pos, out var coords))
        {
            MarkBad(comp, info.Uid, 120f);
            return false;
        }

        comp.Waypoint = info.Uid;
        comp.Goal = coords;
        comp.State = ResidentState.Travel;
        comp.TravelDeadline = now + TimeSpan.FromSeconds(120);
        comp.LastPos = null;
        comp.LastMoved = now;
        comp.StuckLevel = 0;
        GoTo(uid, comp, coords, 0.8f, !comp.ZombieAware || comp.Mode == SurvivalMode.Scout);
        return true;
    }

    private void ChooseNext(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        ReleasePose(uid, comp);

        if (ResumePry(uid, comp, now))
            return;

        WaypointInfo? waypoint = null;
        if (comp.PendingWaypoint is { } pending)
        {
            comp.PendingWaypoint = null;
            waypoint = FindWaypoint(pending);
            if (waypoint != null && IsBad(comp, waypoint.Uid))
                waypoint = null;
        }

        if (waypoint == null && TryStartActivity(uid, comp, xform, now))
            return;

        waypoint ??= PickWaypoint(uid, comp, xform, now);

        if (waypoint != null && BeginTravel(uid, comp, waypoint, now))
            return;

        if (TryPickNearbyPoint(uid, 10f + comp.ExploreCount, out var near))
        {
            comp.ExploreCount = Math.Min(comp.ExploreCount + 2, 20);
            comp.Waypoint = null;
            comp.Goal = near;
            comp.State = ResidentState.Travel;
            comp.TravelDeadline = now + TimeSpan.FromSeconds(40);
            comp.LastPos = null;
            comp.LastMoved = now;
            GoTo(uid, comp, near, 0.8f, true);
            if (_random.Prob(0.15f))
                Say(uid, comp, "nav-explore");

            return;
        }

        comp.State = ResidentState.Dwell;
        comp.DwellUntil = now + TimeSpan.FromSeconds(8);
        comp.NextWander = now + TimeSpan.FromSeconds(4);
        if (OffCooldown(comp, EntityUid.Invalid, "nav-lost", 120f))
            Say(uid, comp, "nav-lost");
    }

    private void ThinkTravel(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (comp.Goal is not { } goal)
        {
            comp.State = ResidentState.Idle;
            return;
        }

        if (IsObstacleBusy(uid))
        {
            comp.LastMoved = now;
            return;
        }

        var arrived = xform.Coordinates.TryDistance(EntityManager, goal, out var distance) && distance <= 1.4f;

        if (!arrived && TryComp<NPCSteeringComponent>(uid, out var steering))
        {
            if (steering.Status == SteeringStatus.InRange)
            {
                arrived = true;
            }
            else if (steering.Status == SteeringStatus.NoPath)
            {
                if (comp.Spot != null && comp.VaultTable == null && TryStartVault(uid, comp, xform, now))
                    return;

                GiveUpTravel(uid, comp, _random.Prob(0.4f) ? "door-locked" : "no-path");
                return;
            }
        }
        else if (!arrived)
        {
            GoTo(uid, comp, goal, 0.8f, comp.Walking);
        }

        if (!arrived)
        {
            if (CheckStuck(uid, comp, xform, now))
                HandleStuck(uid, comp, goal, now);
            else if (now >= comp.TravelDeadline)
                GiveUpTravel(uid, comp, null);

            return;
        }

        StopMoving(uid);
        comp.Goal = null;
        Arrive(uid, comp, xform, now);
    }

    private void HandleStuck(EntityUid uid, ResidentComponent comp, EntityCoordinates goal, TimeSpan now)
    {
        comp.StuckLevel++;
        comp.LastMoved = now;

        if (comp.StuckLevel == 1)
        {
            StopMoving(uid);
            GoTo(uid, comp, goal, 0.8f, comp.Walking);
            return;
        }

        if (comp.StuckLevel == 2 && comp.Spot != null && comp.VaultTable == null && TryStartVault(uid, comp, Transform(uid), now))
            return;

        if (comp.StuckLevel == 2 && TryPickNearbyPoint(uid, 3f, out var side))
        {
            StopMoving(uid);
            GoTo(uid, comp, side, 0.6f, true);
            return;
        }

        GiveUpTravel(uid, comp, "stuck");
    }

    private bool TryDetour(EntityUid uid, ResidentComponent comp, WaypointInfo target, TransformComponent xform, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(xform);
        var direct = (target.Pos - pos).Length();

        WaypointInfo? best = null;
        var bestDist = float.MaxValue;
        foreach (var info in _waypoints)
        {
            if (info.Map != xform.MapID || info.Uid == target.Uid || IsBad(comp, info.Uid))
                continue;

            var fromMe = (info.Pos - pos).Length();
            var toTarget = (info.Pos - target.Pos).Length();
            if (fromMe < 5f || toTarget > direct - 3f || toTarget >= bestDist)
                continue;

            bestDist = toTarget;
            best = info;
        }

        if (best == null)
            return false;

        comp.PendingWaypoint = target.Uid;
        comp.Detours++;
        return BeginTravel(uid, comp, best, now);
    }

    private void GiveUpTravel(EntityUid uid, ResidentComponent comp, string? reason)
    {
        var now = _timing.CurTime;

        if (comp.Spot is { } failedSpot)
            MarkBad(comp, failedSpot, 90f);

        if (comp.Poi is { } failedPoi)
            MarkBad(comp, failedPoi, 90f);

        if (comp.Vendor is { } failedVendor)
            MarkBad(comp, failedVendor, 120f);

        ReleaseSpot(uid, comp);
        StopMoving(uid);
        comp.State = ResidentState.Idle;
        comp.Goal = null;
        comp.LastPos = null;
        comp.StuckLevel = 0;
        comp.PauseUntil = now + TimeSpan.FromSeconds(1);

        if (comp.NeedDetour && comp.NeedArea == "medbay")
        {
            comp.MedbayFails++;
            if (comp.MedbayFails >= 2)
            {
                comp.MedbayFails = 0;
                comp.MedbayBlockedUntil = now + TimeSpan.FromSeconds(_random.NextFloat(240f, 420f));
            }
        }

        if (comp.Waypoint is { } waypoint)
        {
            var fails = comp.FailedGoals.GetValueOrDefault(waypoint) + 1;
            comp.FailedGoals[waypoint] = fails;

            var info = FindWaypoint(waypoint);
            var xform = Transform(uid);
            if (info != null && (reason == "no-path" || reason == "door-locked" || reason == "door-shocked") && comp.Detours < 2 && TryDetour(uid, comp, info, xform, now))
            {
                if (OffCooldown(comp, EntityUid.Invalid, "nav-say", 60f))
                    Say(uid, comp, "nav-detour");

                return;
            }

            var markTime = 60f * Math.Min(fails, 3);
            if (info != null && (reason == "no-path" || reason == "door-locked" || reason == "door-shocked"))
            {
                foreach (var other in _waypoints)
                {
                    if (other.Map == info.Map && (other.Pos - info.Pos).Length() < 10f)
                        MarkBad(comp, other.Uid, markTime);
                }
            }

            MarkBad(comp, waypoint, markTime);
            comp.Detours = 0;
        }

        if (reason != null && OffCooldown(comp, EntityUid.Invalid, "nav-say", 60f))
            Say(uid, comp, reason);
    }

    private void Arrive(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (ArriveActivity(uid, comp, xform, now))
            return;

        if (comp.PendingWaypoint != null)
        {
            comp.State = ResidentState.Idle;
            return;
        }

        comp.State = ResidentState.Dwell;
        comp.LastPos = null;
        comp.Detours = 0;

        var dwellMin = 15f;
        var dwellMax = 60f;
        var kind = ResidentWaypointKind.Walk;
        var area = comp.Area;

        if (comp.Waypoint is { } waypointUid && TryComp<ResidentWaypointComponent>(waypointUid, out var waypoint))
        {
            dwellMin = waypoint.DwellMin;
            dwellMax = waypoint.DwellMax;
            kind = waypoint.Kind;
            var detected = DetectArea(xform.MapID, _transform.GetWorldPosition(xform));
            if (detected != string.Empty)
                area = detected;
            if (!comp.NeedDetour)
            {
                if (waypoint.Route != comp.Route)
                    comp.Route = waypoint.Route;

                comp.RouteOrder = waypoint.Order;
            }

            comp.FailedGoals.Remove(waypointUid);
            comp.RecentWaypoints.Remove(waypointUid);
            comp.RecentWaypoints.Add(waypointUid);
            if (comp.RecentWaypoints.Count > 4)
                comp.RecentWaypoints.RemoveAt(0);
        }

        var changed = area != comp.Area;
        comp.Area = area;
        comp.ExploreCount = 0;

        if (comp.ZombieAware && comp.Mode == SurvivalMode.Scout)
        {
            dwellMin = 6f;
            dwellMax = 12f;
            if (comp.ZombieAreas.Remove(area))
                Say(uid, comp, "zombie-clear", area: area);
        }

        if (comp.ZombieAware && comp.Mode == SurvivalMode.Barricade && comp.BarricadePhase == 0)
        {
            comp.BarricadePhase = 1;
            dwellMin = 600f;
            dwellMax = 600f;
        }

        if (comp.NeedDetour && comp.NeedArea == "medbay")
            comp.MedbayFails = 0;

        if (kind == ResidentWaypointKind.Walk && !comp.NeedDetour && !comp.ZombieAware && comp.Waypoint != null)
        {
            var transit = area is "hallway" or "maintenance";
            dwellMin *= transit ? 0.05f : 0.3f;
            dwellMax *= transit ? 0.12f : 0.4f;
        }

        comp.DwellUntil = now + TimeSpan.FromSeconds(_random.NextFloat(dwellMin, Math.Max(dwellMin, dwellMax)) * (comp.NeedDetour ? 0.5f : 1.3f - comp.Diligence * 0.5f));
        comp.NextWander = now + TimeSpan.FromSeconds(_random.NextFloat(20f, 40f));

        if (changed && !comp.ZombieAware && _random.Prob(0.4f))
            Say(uid, comp, $"area-{area}-arrive");

        if (kind == ResidentWaypointKind.Seat)
        {
            TrySit(uid, comp, xform);
        }
        else if (kind == ResidentWaypointKind.Wall && comp.Waypoint is { } wall)
        {
            _transform.SetWorldRotation(uid, _transform.GetWorldRotation(wall));
            comp.Leaning = true;
            Say(uid, comp, "wall-lean");
        }
    }

    private void TrySit(EntityUid uid, ResidentComponent comp, TransformComponent xform)
    {
        var coords = _transform.GetMapCoordinates(uid);
        EntityUid? best = null;
        var bestDist = 1.8f;

        foreach (var (strap, strapComp) in _lookup.GetEntitiesInRange<StrapComponent>(coords, 1.8f, LookupFlags.Dynamic | LookupFlags.Static))
        {
            if (strapComp.BuckledEntities.Count > 0)
                continue;

            var dist = (_transform.GetWorldPosition(strap) - coords.Position).Length();
            if (dist >= bestDist)
                continue;

            bestDist = dist;
            best = strap;
        }

        if (best is not { } chair)
            return;

        StopMoving(uid);
        if (!_buckle.TryBuckle(uid, uid, chair, null, false))
            return;

        comp.Seated = true;
        Say(uid, comp, comp.Area == "bar" ? "sit-bar" : "sit-down");
    }

    private void ReleasePose(EntityUid uid, ResidentComponent comp)
    {
        ReleaseSpot(uid, comp);
        comp.IdleSince = TimeSpan.Zero;

        if (comp.Seated)
        {
            ForceStand(uid, comp);
            Say(uid, comp, "stand-up");
        }

        if (comp.Leaning)
        {
            comp.Leaning = false;
            if (_random.Prob(0.4f))
                Say(uid, comp, "wall-leave");
        }
    }

    private void ThinkDwell(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (comp.Vendor != null && ThinkVending(uid, comp, now))
            return;

        if (comp.Seated && comp.Spot != null)
            ThinkSeated(uid, comp, now);

        if (TryComp<NPCSteeringComponent>(uid, out var steering) && steering.Status == SteeringStatus.InRange)
            StopMoving(uid);

        if (comp.LeanFace is { } face && !HasComp<NPCSteeringComponent>(uid))
        {
            comp.LeanFace = null;
            _transform.SetWorldRotation(uid, face.ToWorldAngle());
            comp.Leaning = true;
            var leanUntil = now + TimeSpan.FromSeconds(_random.NextFloat(10f, 35f));
            if (leanUntil > comp.DwellUntil)
                comp.DwellUntil = leanUntil;

            Say(uid, comp, "wall-lean");
        }

        if (now >= comp.DwellUntil)
        {
            comp.State = ResidentState.Idle;
            return;
        }

        if (!comp.Seated && !comp.Leaning && comp.LeanFace == null && comp.Poi == null && comp.Vendor == null && comp.Mode == SurvivalMode.None && !comp.ZombieAware)
        {
            if (comp.IdleSince == TimeSpan.Zero)
            {
                comp.IdleSince = now;
            }
            else if (now - comp.IdleSince > TimeSpan.FromSeconds(15))
            {
                comp.IdleSince = TimeSpan.Zero;
                comp.State = ResidentState.Idle;
                return;
            }
        }
        else
        {
            comp.IdleSince = TimeSpan.Zero;
        }

        if (now >= comp.NextSmallTalk && comp.Sociability > 0.3f && _random.Prob(0.1f * comp.Sociability))
        {
            comp.NextSmallTalk = now + TimeSpan.FromSeconds(_random.NextFloat(70f, 160f));
            if (TrySmallTalk(uid, comp, now))
                return;
        }

        if (now >= comp.NextSpeech && !comp.ZombieAware && _random.Prob(0.006f * (0.5f + comp.Sociability)))
        {
            var id = _random.Prob(0.5f) ? $"area-{comp.Area}-idle" : _random.Pick(IdleIds);
            Say(uid, comp, id);
        }

        if (comp.Seated || comp.Leaning || comp.Poi != null || now < comp.NextWander)
            return;

        comp.NextWander = now + TimeSpan.FromSeconds(_random.NextFloat(25f, 60f));

        if (now >= comp.NextLean && _random.Prob(0.12f) && TryFindWallSpot(uid, 6f, out var wallSpot, out var wallFace))
        {
            comp.NextLean = now + TimeSpan.FromSeconds(_random.NextFloat(90f, 240f));
            comp.LeanFace = wallFace;
            GoTo(uid, comp, wallSpot, 0.3f, true);
            return;
        }

        if (_random.Prob(0.4f) && TryPickNearbyPoint(uid, 4f, out var coords))
            GoTo(uid, comp, coords, 0.8f, true);
    }

    private bool TrySmallTalk(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        var coords = _transform.GetMapCoordinates(uid);
        EntityUid? best = null;
        var bestDist = 4f;

        foreach (var other in _lookup.GetEntitiesInRange<ResidentComponent>(coords, 4f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other.Owner == uid || !_mobState.IsAlive(other.Owner) || other.Comp.State != ResidentState.Dwell || HasComp<ZombieComponent>(other.Owner))
                continue;

            var dist = (_transform.GetWorldPosition(other.Owner) - coords.Position).Length();
            if (dist >= bestDist)
                continue;

            bestDist = dist;
            best = other.Owner;
        }

        if (best is not { } partner || !TryComp<ResidentComponent>(partner, out var partnerComp))
            return false;

        if (!comp.Seated)
        {
            StopMoving(uid);
            FaceToward(uid, partner);
        }

        if (!partnerComp.Seated)
        {
            StopMoving(partner);
            FaceToward(partner, uid);
        }

        Say(uid, comp, "chat-start", NameOf(partner), force: true);
        Schedule(partnerComp, "chat-reply", NameOf(uid), string.Empty, _random.NextFloat(2f, 3.5f));

        comp.PauseUntil = now + TimeSpan.FromSeconds(6);
        partnerComp.PauseUntil = now + TimeSpan.FromSeconds(7);
        partnerComp.NextSmallTalk = now + TimeSpan.FromSeconds(100);

        if (!comp.Seated && comp.DwellUntil > now + TimeSpan.FromSeconds(9))
            comp.DwellUntil = now + TimeSpan.FromSeconds(9);

        if (!partnerComp.Seated && partnerComp.DwellUntil > now + TimeSpan.FromSeconds(10))
            partnerComp.DwellUntil = now + TimeSpan.FromSeconds(10);

        var relation = Relate(comp, partner);
        relation.Affinity = Math.Min(100f, relation.Affinity + 2f);
        relation.Meetings++;
        var partnerRelation = Relate(partnerComp, uid);
        partnerRelation.Affinity = Math.Min(100f, partnerRelation.Affinity + 2f);
        partnerRelation.Meetings++;

        ShareKnowledge(uid, comp, partner, partnerComp, now);
        return true;
    }
}

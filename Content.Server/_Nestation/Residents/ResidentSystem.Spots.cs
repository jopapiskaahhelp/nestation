// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared.Buckle.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.VendingMachines.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    [Dependency] private ClimbSystem _climb = default!;

    private sealed class TableInfo
    {
        public EntityUid Uid;
        public EntityUid Grid;
        public Vector2i Tile;
        public Vector2 Pos;
        public int Group = -1;
    }

    private sealed class SpotInfo
    {
        public EntityUid Uid;
        public Vector2 Pos;
        public MapId Map;
        public string Area = string.Empty;
        public int Group = -1;
        public bool Stool;
        public bool Bar;
    }

    private sealed class PoiInfo
    {
        public EntityUid Uid;
        public Vector2 Pos;
        public MapId Map;
        public string Area = string.Empty;
        public string Kind = string.Empty;
    }

    private static readonly string[] SeatKeys = { "chair", "stool", "bench", "sofa", "couch", "pew" };

    private static readonly (string Key, string Kind)[] PoiKeywords =
    {
        ("bookshelf", "shelf"), ("jukebox", "music"), ("boozedispenser", "drinks"), ("sodadispenser", "drinks"),
        ("vendingmachine", "vending"), ("smartfridge", "fridge"), ("kitchenmicrowave", "kitchen"), ("kitchenelectricgrill", "kitchen"),
        ("pianoinstrument", "music"), ("churchorgan", "music"), ("arcade", "arcade"), ("altar", "altar"),
        ("hydroponicstray", "plants"), ("noticeboard", "board"), ("painting", "art"),
    };

    private readonly List<SpotInfo> _spots = new();
    private readonly Dictionary<EntityUid, SpotInfo> _spotIndex = new();
    private readonly List<PoiInfo> _pois = new();
    private readonly Dictionary<int, List<TableInfo>> _tableGroups = new();
    private readonly Dictionary<EntityUid, EntityUid> _claims = new();
    private TimeSpan _nextSpotRefresh;
    private TimeSpan _nextPoiRefresh;

    private static float JourneyWeight(float dist)
    {
        if (dist < 8f)
            return 0.05f;

        if (dist < 20f)
            return 0.05f + (dist - 8f) / 12f * 0.75f;

        return dist < 90f ? 1f : 90f / dist;
    }

    private string ProtoOf(EntityUid uid)
    {
        return MetaData(uid).EntityPrototype?.ID ?? string.Empty;
    }

    private void RefreshSpots(TimeSpan now)
    {
        if (!_cfg.GetCVar(ResidentCVars.AutoActivities))
            return;

        RefreshPois(now);

        if (now < _nextSpotRefresh)
            return;

        _nextSpotRefresh = now + TimeSpan.FromSeconds(20);
        _spots.Clear();
        _spotIndex.Clear();
        _tableGroups.Clear();

        var tables = new Dictionary<(EntityUid Grid, Vector2i Tile), TableInfo>();
        var tableQuery = EntityQueryEnumerator<ClimbableComponent, TransformComponent>();
        while (tableQuery.MoveNext(out var uid, out _, out var xform))
        {
            if (!xform.Anchored || xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
                continue;

            if (!ProtoOf(uid).Contains("table", StringComparison.OrdinalIgnoreCase))
                continue;

            var tile = _maps.TileIndicesFor((gridUid, grid), xform.Coordinates);
            tables[(gridUid, tile)] = new TableInfo
            {
                Uid = uid,
                Grid = gridUid,
                Tile = tile,
                Pos = _transform.GetWorldPosition(xform),
            };
        }

        var group = 0;
        foreach (var start in tables.Values)
        {
            if (start.Group >= 0)
                continue;

            var members = new List<TableInfo>();
            var queue = new Queue<TableInfo>();
            start.Group = group;
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                var table = queue.Dequeue();
                members.Add(table);

                foreach (var dir in CardinalDirs)
                {
                    var key = (table.Grid, table.Tile + new Vector2i((int) dir.X, (int) dir.Y));
                    if (!tables.TryGetValue(key, out var next) || next.Group >= 0)
                        continue;

                    next.Group = group;
                    queue.Enqueue(next);
                }
            }

            _tableGroups[group] = members;
            group++;
        }

        var seatQuery = EntityQueryEnumerator<StrapComponent, TransformComponent>();
        while (seatQuery.MoveNext(out var uid, out _, out var xform))
        {
            var id = ProtoOf(uid);
            var isSeat = false;
            foreach (var key in SeatKeys)
            {
                if (!id.Contains(key, StringComparison.OrdinalIgnoreCase))
                    continue;

                isSeat = true;
                break;
            }

            if (!isSeat || id.Contains("wheelchair", StringComparison.OrdinalIgnoreCase) || _container.IsEntityInContainer(uid))
                continue;

            var pos = _transform.GetWorldPosition(xform);
            var area = DetectArea(xform.MapID, pos);
            var stool = id.Contains("stool", StringComparison.OrdinalIgnoreCase);

            var tableGroup = -1;
            if (xform.GridUid is { } gridUid && TryComp<MapGridComponent>(gridUid, out var grid))
            {
                var tile = _maps.TileIndicesFor((gridUid, grid), xform.Coordinates);
                foreach (var dir in CardinalDirs)
                {
                    if (!tables.TryGetValue((gridUid, tile + new Vector2i((int) dir.X, (int) dir.Y)), out var adjacent))
                        continue;

                    tableGroup = adjacent.Group;
                    break;
                }
            }

            var info = new SpotInfo
            {
                Uid = uid,
                Pos = pos,
                Map = xform.MapID,
                Area = area,
                Group = tableGroup,
                Stool = stool,
                Bar = id.Contains("stoolbar", StringComparison.OrdinalIgnoreCase) || (stool && area == "bar"),
            };

            _spots.Add(info);
            _spotIndex[uid] = info;
        }

        var stale = new List<EntityUid>();
        foreach (var (spot, resident) in _claims)
        {
            if (!Exists(spot) || !Exists(resident) || !_mobState.IsAlive(resident)
                || !TryComp<ResidentComponent>(resident, out var comp) || comp.Spot != spot)
                stale.Add(spot);
        }

        foreach (var spot in stale)
            _claims.Remove(spot);
    }

    private void RefreshPois(TimeSpan now)
    {
        if (now < _nextPoiRefresh)
            return;

        _nextPoiRefresh = now + TimeSpan.FromSeconds(60);
        _pois.Clear();

        var query = EntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var meta, out var xform))
        {
            if (!xform.Anchored || meta.EntityPrototype is not { } proto)
                continue;

            foreach (var (key, kind) in PoiKeywords)
            {
                if (!proto.ID.Contains(key, StringComparison.OrdinalIgnoreCase))
                    continue;

                var pos = _transform.GetWorldPosition(xform);
                _pois.Add(new PoiInfo
                {
                    Uid = uid,
                    Pos = pos,
                    Map = xform.MapID,
                    Area = DetectArea(xform.MapID, pos),
                    Kind = kind,
                });
                break;
            }
        }
    }

    private bool SpotFree(EntityUid spot, EntityUid self)
    {
        if (!TryComp<StrapComponent>(spot, out var strap) || strap.BuckledEntities.Count > 0)
            return false;

        return !_claims.TryGetValue(spot, out var owner) || owner == self;
    }

    private void ReleaseSpot(EntityUid uid, ResidentComponent comp)
    {
        if (comp.Spot is { } spot && _claims.TryGetValue(spot, out var owner) && owner == uid)
            _claims.Remove(spot);

        comp.Spot = null;
        comp.Poi = null;
        comp.VaultTable = null;
        comp.Vendor = null;
    }

    private float NeedBoost(ResidentComponent comp, string area, float hp)
    {
        var boost = 1f;
        var hungry = comp.HungerRatio < 0.6f || comp.ThirstRatio < 0.6f;

        if (hungry && (area == "kitchen" || area == "bar"))
            boost *= 4f;

        if (area == "bar" && comp.Traits.HasFlag(ResidentTrait.Drinker))
            boost *= 2f;

        if (area == "chapel" && comp.Traits.HasFlag(ResidentTrait.Pious))
            boost *= 3f;

        if (area == "medbay" && hp < 0.7f)
            boost *= 5f;

        if (area == comp.Route)
            boost *= 3f;

        if (comp.AvoidAreas.TryGetValue(area, out var until) && until > _timing.CurTime)
            boost *= 0.1f;

        return boost;
    }

    private T? PickWeighted<T>(List<(T Item, float Weight)> list) where T : class
    {
        var total = 0f;
        foreach (var (_, weight) in list)
            total += weight;

        if (total <= 0f)
            return null;

        var roll = _random.NextFloat(0f, total);
        foreach (var (item, weight) in list)
        {
            roll -= weight;
            if (roll <= 0f)
                return item;
        }

        return list.Count > 0 ? list[^1].Item : null;
    }

    private bool TryStartActivity(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (!_cfg.GetCVar(ResidentCVars.AutoActivities) || comp.ZombieAware || SeekingCure(comp, now) || comp.Mode != SurvivalMode.None)
            return false;

        if (TryStartSit(uid, comp, xform, now))
            return true;

        if (_waypoints.Count == 0 || _random.Prob(0.35f))
            return TryStartPoi(uid, comp, xform, now);

        return false;
    }

    private bool HasRefreshment(EntityUid uid)
    {
        foreach (var item in _hands.EnumerateHeld(uid))
        {
            var category = ItemCategory(item);
            if (category is "food" or "drink" or "alcohol")
                return true;
        }

        return false;
    }

    private bool TryGrabRefreshment(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        var drinker = comp.Traits.HasFlag(ResidentTrait.Drinker) || comp.Area == "bar";
        var found = FindLoose(uid, comp, 14f, (category, _) => category is "food" or "drink" || (category == "alcohol" && drinker));
        if (found is not { } pick)
            return false;

        comp.SitIntent = now + TimeSpan.FromSeconds(60);
        StartTask(uid, comp, ResidentTaskKind.Pickup, pick.Item, "refreshment", 30f, now);
        return true;
    }

    private bool TryStartSit(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        var intent = now < comp.SitIntent;
        if (!intent && now < comp.NextSpot)
            return false;

        comp.NextSpot = now + TimeSpan.FromSeconds(_random.NextFloat(15f, 40f));

        var hp = HealthFraction(uid);
        if (hp < 0.5f)
            return false;

        var hungry = comp.HungerRatio < 0.7f || comp.ThirstRatio < 0.7f;
        var atBar = comp.Area == "bar";

        if (!intent)
        {
            var want = 0.2f + 0.2f * comp.Sociability
                + (comp.Traits.HasFlag(ResidentTrait.Lazy) ? 0.2f : 0f)
                - (comp.Traits.HasFlag(ResidentTrait.Hardworking) ? 0.12f : 0f)
                + (hungry && (comp.Area == "kitchen" || atBar) ? 0.3f : 0f)
                + (atBar && comp.Traits.HasFlag(ResidentTrait.Drinker) ? 0.35f : 0f);

            if (!_random.Prob(Math.Clamp(want, 0.05f, 0.9f)))
                return false;
        }

        var mates = new Dictionary<int, List<EntityUid>>();
        foreach (var (spotUid, resident) in _claims)
        {
            if (resident == uid || !_spotIndex.TryGetValue(spotUid, out var claimed) || claimed.Group < 0)
                continue;

            if (!mates.TryGetValue(claimed.Group, out var group))
                mates[claimed.Group] = group = new List<EntityUid>();

            group.Add(resident);
        }

        var pos = _transform.GetWorldPosition(xform);
        var list = new List<(SpotInfo Spot, float Weight)>();
        foreach (var spot in _spots)
        {
            if (spot.Map != xform.MapID || IsBad(comp, spot.Uid) || !SpotFree(spot.Uid, uid))
                continue;

            var dist = (spot.Pos - pos).Length();
            if (dist > 45f)
                continue;

            var weight = intent ? 1f / (1f + dist / 12f) : JourneyWeight(dist);
            weight *= NeedBoost(comp, spot.Area, hp);

            if (!intent && spot.Area != comp.Area)
                weight *= 2f;

            if (spot.Bar)
                weight *= comp.Traits.HasFlag(ResidentTrait.Drinker) || hungry ? 3f : 1.2f;

            if (spot.Group >= 0 && mates.TryGetValue(spot.Group, out var seated))
            {
                var friend = false;
                var enemy = false;
                foreach (var mate in seated)
                {
                    if (!comp.Relations.TryGetValue(mate, out var relation))
                        continue;

                    friend |= relation.Affinity >= 30f;
                    enemy |= relation.Affinity <= -20f;
                }

                if (enemy)
                    weight *= 0.1f;
                else if (comp.Sociability >= 0.5f)
                    weight *= (1f + 1.5f * seated.Count) * (friend ? 2f : 1f);
                else
                    weight *= MathF.Pow(0.4f, seated.Count);

                if (comp.Traits.HasFlag(ResidentTrait.Quiet))
                    weight *= 0.5f;
            }

            list.Add((spot, weight));
        }

        if (PickWeighted(list) is not { } chosen)
            return false;

        if (!intent && !HasRefreshment(uid) && (hungry || atBar || chosen.Area == "kitchen") && _random.Prob(0.7f)
            && (TryGrabRefreshment(uid, comp, now) || TryStartVending(uid, comp, xform, now, false, true)))
            return true;

        comp.Spot = chosen.Uid;
        comp.Poi = null;
        comp.VaultTries = 0;
        comp.SitIntent = TimeSpan.Zero;
        _claims[chosen.Uid] = uid;

        BeginActivityTravel(uid, comp, Transform(chosen.Uid).Coordinates, 0.8f, now);
        return true;
    }

    private bool TryStartPoi(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (now < comp.NextPoi)
            return false;

        comp.NextPoi = now + TimeSpan.FromSeconds(_random.NextFloat(20f, 50f));

        var pos = _transform.GetWorldPosition(xform);
        var hp = HealthFraction(uid);

        var crowd = new List<Vector2>();
        var others = EntityQueryEnumerator<ResidentComponent, TransformComponent>();
        while (others.MoveNext(out var other, out _, out var otherXform))
        {
            if (other != uid && otherXform.MapID == xform.MapID)
                crowd.Add(_transform.GetWorldPosition(otherXform));
        }

        var list = new List<(PoiInfo Poi, float Weight)>();
        foreach (var poi in _pois)
        {
            if (poi.Map != xform.MapID || IsBad(comp, poi.Uid) || comp.RecentWaypoints.Contains(poi.Uid))
                continue;

            var dist = (poi.Pos - pos).Length();
            if (dist < 8f || dist > 120f)
                continue;

            var weight = JourneyWeight(dist);
            weight *= NeedBoost(comp, poi.Area, hp);

            if (poi.Area != comp.Area)
                weight *= 2f;

            weight /= 1f + CrowdAt(poi.Pos, crowd) * 0.5f;
            list.Add((poi, weight));
        }

        if (PickWeighted(list) is not { } chosen || !TryResolveNear(chosen.Map, chosen.Pos, out var coords))
            return false;

        comp.Poi = chosen.Uid;
        comp.Spot = null;
        comp.NeedDetour = false;

        BeginActivityTravel(uid, comp, coords, 0.6f, now);
        return true;
    }

    private void BeginActivityTravel(EntityUid uid, ResidentComponent comp, EntityCoordinates goal, float range, TimeSpan now)
    {
        comp.Waypoint = null;
        comp.Goal = goal;
        comp.State = ResidentState.Travel;
        comp.Walking = true;
        comp.TravelDeadline = now + TimeSpan.FromSeconds(60);
        comp.LastPos = null;
        comp.LastMoved = now;
        comp.StuckLevel = 0;
        comp.Detours = 0;

        GoTo(uid, comp, goal, range, true);
    }

    private bool ArriveActivity(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (comp.VaultTable is { } table)
        {
            comp.VaultTable = null;
            DoVault(uid, comp, table, now);
            return true;
        }

        if (comp.Vendor is { } vendor)
        {
            ArriveAtVendor(uid, comp, vendor, now);
            return true;
        }

        if (comp.Spot is { } spot)
        {
            ArriveAtSpot(uid, comp, spot, now);
            return true;
        }

        if (comp.Poi is { } poi)
        {
            ArriveAtPoi(uid, comp, xform, poi, now);
            return true;
        }

        return false;
    }

    private void ArriveAtSpot(EntityUid uid, ResidentComponent comp, EntityUid spot, TimeSpan now)
    {
        StopMoving(uid);
        comp.Goal = null;
        comp.LastPos = null;

        if (!Exists(spot) || !SpotFree(spot, uid) || !_buckle.TryBuckle(uid, uid, spot, null, false))
        {
            if (Exists(spot) && TryStartVault(uid, comp, Transform(uid), now))
                return;

            MarkBad(comp, spot, 90f);
            ReleaseSpot(uid, comp);
            comp.State = ResidentState.Idle;
            comp.PauseUntil = now + TimeSpan.FromSeconds(1);
            return;
        }

        var info = _spotIndex.GetValueOrDefault(spot);
        if (info != null && info.Area != string.Empty)
            comp.Area = info.Area;

        var bar = info?.Bar ?? false;
        var seconds = _random.NextFloat(bar ? 60f : 40f, bar ? 200f : 150f) * (1.3f - comp.Diligence * 0.5f);

        comp.Seated = true;
        comp.VaultTries = 0;
        comp.State = ResidentState.Dwell;
        comp.DwellUntil = now + TimeSpan.FromSeconds(seconds);
        comp.NextWander = comp.DwellUntil;
        comp.NextBite = now + TimeSpan.FromSeconds(_random.NextFloat(4f, 9f));
        comp.NextSmallTalk = now + TimeSpan.FromSeconds(_random.NextFloat(10f, 25f));

        EntityUid? neighbour = null;
        if (info != null && info.Group >= 0)
        {
            foreach (var (otherSpot, resident) in _claims)
            {
                if (resident != uid && _spotIndex.TryGetValue(otherSpot, out var other) && other.Group == info.Group)
                {
                    neighbour = resident;
                    break;
                }
            }
        }

        if (neighbour is { } mate && _random.Prob(0.4f))
            Say(uid, comp, "seat-join", NameOf(mate));
        else
            Say(uid, comp, bar ? "sit-bar" : "sit-down");
    }

    private void ArriveAtPoi(EntityUid uid, ResidentComponent comp, TransformComponent xform, EntityUid poi, TimeSpan now)
    {
        StopMoving(uid);
        comp.Goal = null;
        comp.LastPos = null;
        comp.State = ResidentState.Dwell;

        if (Exists(poi))
            FaceToward(uid, poi);

        var detected = DetectArea(xform.MapID, _transform.GetWorldPosition(xform));
        if (detected != string.Empty)
            comp.Area = detected;

        comp.RecentWaypoints.Remove(poi);
        comp.RecentWaypoints.Add(poi);
        if (comp.RecentWaypoints.Count > 4)
            comp.RecentWaypoints.RemoveAt(0);

        var seconds = _random.NextFloat(10f, 40f) * (1.3f - comp.Diligence * 0.5f);
        comp.DwellUntil = now + TimeSpan.FromSeconds(seconds);
        comp.NextWander = comp.DwellUntil + TimeSpan.FromSeconds(5);

        if (HasComp<VendingMachineComponent>(poi) && _random.Prob(0.6f) && TryBuyAt(uid, comp, poi, now))
            return;

        if (_random.Prob(0.3f))
            Say(uid, comp, $"area-{comp.Area}-idle");
    }

    private void ThinkSeated(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (now >= comp.NextBite)
        {
            comp.NextBite = now + TimeSpan.FromSeconds(_random.NextFloat(7f, 16f));
            if (TrySeatedConsume(uid, comp, now))
                return;
        }

        if (now >= comp.NextSmallTalk && comp.Sociability > 0.25f && _random.Prob(0.3f * comp.Sociability + 0.1f))
        {
            comp.NextSmallTalk = now + TimeSpan.FromSeconds(_random.NextFloat(25f, 60f));
            TrySmallTalk(uid, comp, now);
        }
    }

    private bool TrySeatedConsume(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        foreach (var item in _hands.EnumerateHeld(uid))
        {
            var category = ItemCategory(item);
            if (category is not ("food" or "drink" or "alcohol"))
                continue;

            if (category == "alcohol" && !comp.Traits.HasFlag(ResidentTrait.Drinker) && !_random.Prob(0.3f))
                continue;

            if (!TryEat(uid, comp, item, now))
            {
                MarkBad(comp, item, 300f);
                break;
            }

            Say(uid, comp, category == "alcohol" ? "drink-sip" : $"item-{category}-use", item: ItemName(item), force: true);
            return true;
        }

        return false;
    }

    private bool TryStartVault(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (!_cfg.GetCVar(ResidentCVars.Vault) || comp.VaultTries >= 2 || comp.Spot is not { } spotUid)
            return false;

        if (!_spotIndex.TryGetValue(spotUid, out var spot) || spot.Group < 0 || !_tableGroups.TryGetValue(spot.Group, out var tables))
            return false;

        var pos = _transform.GetWorldPosition(xform);
        TableInfo? best = null;
        var bestDist = 25f;
        foreach (var table in tables)
        {
            if (!Exists(table.Uid))
                continue;

            var dist = (table.Pos - pos).Length();
            if (dist >= bestDist)
                continue;

            bestDist = dist;
            best = table;
        }

        if (best == null)
            return false;

        EntityCoordinates? near = null;
        var nearDist = float.MaxValue;
        foreach (var dir in CardinalDirs)
        {
            if (!TryResolveFloor(xform.MapID, best.Pos + dir, out var coords))
                continue;

            var dist = (best.Pos + dir - pos).Length();
            if (dist >= nearDist)
                continue;

            nearDist = dist;
            near = coords;
        }

        if (near is not { } approach)
            return false;

        comp.VaultTries++;
        comp.VaultTable = best.Uid;
        StopMoving(uid);
        BeginActivityTravel(uid, comp, approach, 0.7f, now);
        return true;
    }

    private void DoVault(EntityUid uid, ResidentComponent comp, EntityUid table, TimeSpan now)
    {
        StopMoving(uid);

        if (!Exists(table) || comp.Spot is not { } spot || !Exists(spot) || !_climb.TryClimb(uid, uid, table, out _))
        {
            GiveUpTravel(uid, comp, "no-path");
            return;
        }

        comp.VaultUntil = now + TimeSpan.FromSeconds(4);
        comp.PauseUntil = now + TimeSpan.FromSeconds(3.5f);
        comp.State = ResidentState.Travel;
        comp.Goal = Transform(spot).Coordinates;
        comp.TravelDeadline = now + TimeSpan.FromSeconds(30);
        comp.LastPos = null;
        comp.LastMoved = now;
        Say(uid, comp, "vault-over", force: true);
    }
}

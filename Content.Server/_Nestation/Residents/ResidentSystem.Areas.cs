// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private sealed class RoomInfo
    {
        public string Area = "room";
        public TimeSpan Until;
    }

    private const int MaxRoomTiles = 700;

    private readonly Dictionary<(EntityUid Grid, Vector2i Tile), RoomInfo> _roomCache = new();

    private static readonly (string Key, string Area, int Weight)[] AreaKeywords =
    {
        ("beaconbar", "bar", 5), ("beaconkitchen", "kitchen", 5), ("beaconbotany", "botany", 5), ("beaconbridge", "bridge", 5),
        ("beaconcargo", "cargo", 5), ("beaconqmroom", "cargo", 4), ("beaconsalvage", "salvage", 5), ("beaconchapel", "chapel", 5),
        ("beaconmedbay", "medbay", 5), ("beaconchemistry", "medbay", 4), ("beaconmorgue", "medbay", 4), ("beaconrnd", "science", 5),
        ("beaconrdroom", "science", 4), ("beaconartifactlab", "science", 4), ("beaconrobotics", "science", 4),
        ("beaconengineering", "engineering", 5), ("beaconatmospherics", "atmos", 5), ("beaconjanitor", "janitor", 5),
        ("beacondorms", "dorms", 5), ("beaconarrivals", "arrivals", 5), ("beaconarmory", "security", 5), ("beaconwardens", "security", 4),
        ("boozedispenser", "bar", 3), ("sodadispenser", "bar", 2), ("signbar", "bar", 3), ("stoolbar", "bar", 2), ("jukebox", "bar", 2),
        ("windoorbar", "bar", 3), ("airlockbar", "bar", 3), ("vendingbardrobe", "bar", 3), ("lockerbooze", "bar", 2),
        ("chefdrobe", "kitchen", 3), ("smartfridge", "kitchen", 2), ("hydrobe", "botany", 3), ("lockerbotanist", "botany", 3),
        ("airlockhydro", "botany", 2), ("hospitalcurtains", "medbay", 2), ("exosuitfabricator", "science", 3), ("suitstoragesec", "security", 3),
        ("playerstationai", "bridge", 3), ("boxingbell", "gym", 3), ("churchorgan", "chapel", 3), ("vendingmachinechapel", "chapel", 3),
        ("vendingmachinetheater", "theatre", 3),
        ("barsign", "bar", 3), ("boozeomat", "bar", 3), ("vendingmachinebooze", "bar", 3), ("vendingmachinesoda", "bar", 1), ("keg", "bar", 1),
        ("microwave", "kitchen", 3), ("deepfry", "kitchen", 3), ("meatspike", "kitchen", 3), ("kitchenreagent", "kitchen", 2), ("fridge", "kitchen", 2),
        ("oven", "kitchen", 2), ("chefvend", "kitchen", 3), ("vendingmachinedinnerware", "kitchen", 2),
        ("hydroponics", "botany", 2), ("hydrotray", "botany", 2), ("seedextractor", "botany", 3), ("biogenerator", "botany", 3), ("vendingmachinenutri", "botany", 3),
        ("cargotelepad", "cargo", 3), ("computercargo", "cargo", 3), ("cargoshuttle", "cargo", 3), ("conveyor", "cargo", 1),
        ("salvage", "salvage", 3), ("miningdrill", "salvage", 2),
        ("smes", "engineering", 2), ("substation", "engineering", 2), ("gravitygenerator", "engineering", 3), ("singularity", "engineering", 3),
        ("tegcirculator", "engineering", 3), ("solarcontrol", "engineering", 2), ("vendingmachineengi", "engineering", 3), ("generatorbasic", "engineering", 2),
        ("atmosmonitoring", "atmos", 3), ("gasmixer", "atmos", 2), ("gasthermomachine", "atmos", 2), ("gaspipe", "atmos", 1), ("gaspressurepump", "atmos", 1), ("canister", "atmos", 1),
        ("medicalscanner", "medbay", 3), ("cryotube", "medbay", 3), ("chemmaster", "medbay", 3), ("chemdispenser", "medbay", 3), ("defibrillator", "medbay", 2),
        ("vendingmachinemedical", "medbay", 3), ("wallmed", "medbay", 3), ("stasisbed", "medbay", 2),
        ("protolathe", "science", 3), ("circuitimprinter", "science", 3), ("serverrnd", "science", 3), ("computerresearch", "science", 3), ("anomaly", "science", 2), ("artifact", "science", 2),
        ("computersecurity", "security", 3), ("flasher", "security", 3), ("vendingmachinesec", "security", 3), ("secdrobe", "security", 3), ("lockersecurity", "security", 2),
        ("armory", "security", 3), ("brig", "security", 2),
        ("computercomms", "bridge", 3), ("computeridentification", "bridge", 3), ("computercrewmonitoring", "bridge", 2), ("lockercaptain", "bridge", 3),
        ("computeremergencyshuttle", "bridge", 3), ("computeralert", "bridge", 2),
        ("dresser", "dorms", 2), ("bedsheet", "dorms", 1), ("lockerdorm", "dorms", 3),
        ("bookshelf", "library", 3),
        ("altar", "chapel", 3), ("pew", "chapel", 3), ("chaplain", "chapel", 2), ("coffin", "chapel", 2),
        ("janitor", "janitor", 3), ("mopbucket", "janitor", 3), ("janidrobe", "janitor", 3), ("cleanbot", "janitor", 2),
        ("curtain", "theatre", 3), ("theatre", "theatre", 3), ("stage", "theatre", 2), ("clowndrobe", "theatre", 3),
        ("punching", "gym", 3), ("weight", "gym", 3), ("treadmill", "gym", 3),
        ("arrivals", "arrivals", 3), ("latejoin", "arrivals", 3),
        ("kitchen", "kitchen", 2),
    };

    private bool HasDoorAt(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        foreach (var ent in _maps.GetAnchoredEntities(gridUid, grid, tile))
        {
            if (HasComp<DoorComponent>(ent))
                return true;
        }

        return false;
    }

    public string DetectArea(MapId map, Vector2 pos)
    {
        if (!_maps.TryFindGridAt(map, pos, out var gridUid, out var grid))
            return string.Empty;

        var coords = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, pos));
        var tile = _maps.TileIndicesFor((gridUid, grid), coords);
        var now = _timing.CurTime;

        if (_roomCache.TryGetValue((gridUid, tile), out var cached) && cached.Until > now)
            return cached.Area;

        if (_roomCache.Count > 20000)
            _roomCache.Clear();

        return ScanRoom(gridUid, grid, tile, now);
    }

    private string ScanRoom(EntityUid gridUid, MapGridComponent grid, Vector2i start, TimeSpan now)
    {
        var tiles = new HashSet<Vector2i> { start };
        var doorTiles = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        queue.Enqueue(start);

        var scores = new Dictionary<string, int>();
        var plating = 0;
        var minX = start.X;
        var maxX = start.X;
        var minY = start.Y;
        var maxY = start.Y;

        while (queue.Count > 0 && tiles.Count < MaxRoomTiles)
        {
            var current = queue.Dequeue();

            var tileRef = _maps.GetTileRef(gridUid, grid, current);
            if (_turf.GetContentTileDefinition(tileRef).ID.Contains("Plating", StringComparison.OrdinalIgnoreCase))
                plating++;

            foreach (var ent in _maps.GetAnchoredEntities(gridUid, grid, current))
            {
                var id = (MetaData(ent).EntityPrototype?.ID ?? string.Empty).ToLowerInvariant();
                foreach (var (key, area, weight) in AreaKeywords)
                {
                    if (!id.Contains(key))
                        continue;

                    scores[area] = scores.GetValueOrDefault(area) + weight;
                    break;
                }
            }

            foreach (var dir in CardinalDirs)
            {
                var next = current + new Vector2i((int) dir.X, (int) dir.Y);
                if (tiles.Contains(next) || doorTiles.Contains(next))
                    continue;

                if (HasDoorAt(gridUid, grid, next))
                {
                    doorTiles.Add(next);
                    continue;
                }

                if (_maps.GetTileRef(gridUid, grid, next).Tile.IsEmpty || _turf.IsTileBlocked(gridUid, next, CollisionGroup.Impassable, grid))
                    continue;

                tiles.Add(next);
                queue.Enqueue(next);
                minX = Math.Min(minX, next.X);
                maxX = Math.Max(maxX, next.X);
                minY = Math.Min(minY, next.Y);
                maxY = Math.Max(maxY, next.Y);
            }
        }

        var best = string.Empty;
        var bestScore = 0;
        foreach (var (area, score) in scores)
        {
            if (score <= bestScore)
                continue;

            bestScore = score;
            best = area;
        }

        var platingRatio = tiles.Count > 0 ? plating / (float) tiles.Count : 0f;
        var width = maxX - minX + 1;
        var height = maxY - minY + 1;
        var longSide = Math.Max(width, height);
        var shortSide = Math.Max(1, Math.Min(width, height));
        var averageWidth = tiles.Count / (float) longSide;
        var elongation = longSide / (float) shortSide;

        string result;
        if (platingRatio >= 0.6f && bestScore < 6)
            result = "maintenance";
        else if (bestScore >= 3)
            result = best;
        else if (platingRatio >= 0.5f)
            result = "maintenance";
        else if ((averageWidth <= 3.6f && elongation >= 2f) || tiles.Count >= MaxRoomTiles || doorTiles.Count >= 5)
            result = "hallway";
        else
            result = "room";

        var info = new RoomInfo
        {
            Area = result,
            Until = now + TimeSpan.FromSeconds(120),
        };

        foreach (var tile in tiles)
            _roomCache[(gridUid, tile)] = info;

        return result;
    }

    private void UpdateArea(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (now < comp.NextAreaCheck)
            return;

        comp.NextAreaCheck = now + TimeSpan.FromSeconds(2);

        var detected = DetectArea(xform.MapID, _transform.GetWorldPosition(xform));
        if (detected == string.Empty || detected == comp.Area)
            return;

        comp.Area = detected;

        if (!comp.ZombieAware && _random.Prob(0.12f))
            Say(uid, comp, $"area-{detected}-arrive");
    }
}

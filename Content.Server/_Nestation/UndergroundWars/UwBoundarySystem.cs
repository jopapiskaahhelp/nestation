// Nestation New City CC BY-NC 3.0
using System.Numerics;
using System.Linq;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwBoundarySystem : EntitySystem
{
    private static readonly TimeSpan RetreatGrace = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan ReturnTime = TimeSpan.FromSeconds(5);
    private static readonly Vector2i[] Steps = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _threshold = default!;
    [Dependency] private UwRoundSystem _round = default!;
    [Dependency] private UwTeamSystem _team = default!;

    private readonly Dictionary<UwTeam, (EntityUid Grid, HashSet<Vector2i> Tiles)> _zones = new();
    private Dictionary<EntityUid, TimeSpan> _deadlines = new();
    private readonly Dictionary<UwTeam, (EntityUid Grid, HashSet<Vector2i> Tiles)> _stageZones = new();
    private (UwStage Stage, int Step) _stageBuilt;
    private TimeSpan _grace;
    private TimeSpan _next;
    private bool _built;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _zones.Clear();
            _stageZones.Clear();
            _stageBuilt = default;
            _grace = TimeSpan.Zero;
            _deadlines.Clear();
            _built = false;
            _next = TimeSpan.Zero;
        });
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _next)
            return;

        _next = now + Interval;

        if (_round.Phase is UwPhase.Ended or UwPhase.Transition)
        {
            _deadlines.Clear();
            return;
        }

        var siege = _round.Phase == UwPhase.Siege;
        if (siege)
        {
            if (_stageBuilt != (_round.Stage, _round.Step))
            {
                _stageBuilt = (_round.Stage, _round.Step);
                _grace = _round.Step > 1 ? now + RetreatGrace : TimeSpan.Zero;
                BuildStage(_round.Stage, _round.Step);
            }

            if (now < _grace)
            {
                _deadlines.Clear();
                return;
            }
        }
        else if (!_built)
        {
            Build();
        }

        var zones = siege ? _stageZones : _zones;
        if (zones.Count == 0)
        {
            _deadlines.Clear();
            return;
        }

        var deadlines = new Dictionary<EntityUid, TimeSpan>();

        var query = EntityQueryEnumerator<UwMapUserComponent, ActorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var actor, out var xform))
        {
            var team = _team.GetTeam(uid);
            if (team == UwTeam.None || HasComp<GhostComponent>(uid) || _mobState.IsDead(uid))
                continue;

            var forbidden = _round.Phase switch
            {
                UwPhase.Capture => UwJobs.Opposite(team),
                UwPhase.Siege => team,
                _ => _round.Attacker,
            };
            if (!Inside(zones, forbidden, xform))
                continue;

            if (!_deadlines.TryGetValue(uid, out var deadline))
                deadline = now + ReturnTime;

            if (now >= deadline)
            {
                Kill(uid);
                continue;
            }

            deadlines[uid] = deadline;
            RaiseNetworkEvent(new UwBoundaryEvent { TimeLeft = (float) (deadline - now).TotalSeconds }, actor.PlayerSession);
        }

        _deadlines = deadlines;
    }

    private bool Inside(Dictionary<UwTeam, (EntityUid Grid, HashSet<Vector2i> Tiles)> zones, UwTeam zone, TransformComponent xform)
    {
        return zones.TryGetValue(zone, out var area)
               && xform.GridUid == area.Grid
               && TryComp<MapGridComponent>(area.Grid, out var grid)
               && area.Tiles.Contains(_maps.WorldToTile(area.Grid, grid, _transform.GetWorldPosition(xform)));
    }

    private void Kill(EntityUid uid)
    {
        if (!_threshold.TryGetDeadThreshold(uid, out var threshold))
            return;

        var damage = new DamageSpecifier();
        damage.DamageDict["Cellular"] = threshold.Value;
        _damageable.TryChangeDamage(uid, damage, ignoreResistances: true);
    }

    private bool IsOuterWall(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        return _maps.GetAnchoredEntities(gridUid, grid, tile)
            .Any(uid => MetaData(uid).EntityPrototype?.ID.Contains("Indestructible") == true);
    }

    private void Build()
    {
        Build(UwTeam.Deep, UwSpawnKind.DeepStart, UwSpawnKind.SurfaceStart);
        Build(UwTeam.Surface, UwSpawnKind.SurfaceStart, UwSpawnKind.DeepStart);
    }

    private void Build(UwTeam team, UwSpawnKind own, UwSpawnKind enemy)
    {
        var markers = new HashSet<Vector2i>();
        EntityUid? gridUid = null;

        var boundaries = EntityQueryEnumerator<UwBoundaryComponent, TransformComponent>();
        while (boundaries.MoveNext(out _, out var boundary, out var xform))
        {
            if (boundary.Step != 0 || boundary.Team != team || xform.GridUid is not { } found || !TryComp<MapGridComponent>(found, out var foundGrid))
                continue;

            gridUid = found;
            markers.Add(_maps.WorldToTile(found, foundGrid, _transform.GetWorldPosition(xform)));
        }

        if (gridUid is not { } uid || !TryComp<MapGridComponent>(uid, out var grid))
            return;

        _built = true;

        Vector2i? start = null;
        Vector2i? enemyStart = null;

        var spawns = EntityQueryEnumerator<UwSpawnMarkerComponent, TransformComponent>();
        while (spawns.MoveNext(out _, out var marker, out var xform))
        {
            if (xform.GridUid != uid)
                continue;

            var tile = _maps.WorldToTile(uid, grid, _transform.GetWorldPosition(xform));
            if (marker.Kind == own)
                start = tile;
            else if (marker.Kind == enemy)
                enemyStart = tile;
        }

        if (start is not { } origin)
            return;

        var zone = Flood(uid, grid, origin, markers);

        if (enemyStart is { } other && zone.Contains(other))
        {
            Log.Error($"Underground Wars: boundary of {team} has a gap");
            return;
        }

        zone.UnionWith(markers);
        _zones[team] = (uid, zone);
    }

    private HashSet<Vector2i> Flood(EntityUid uid, MapGridComponent grid, Vector2i origin, HashSet<Vector2i> markers)
    {
        var zone = new HashSet<Vector2i> { origin };
        var open = new Queue<Vector2i>();
        open.Enqueue(origin);

        while (open.TryDequeue(out var current))
        {
            foreach (var step in Steps)
            {
                var next = current + step;
                if (markers.Contains(next)
                    || !_maps.TryGetTileRef(uid, grid, next, out var tileRef)
                    || tileRef.Tile.IsEmpty
                    || IsOuterWall(uid, grid, next)
                    || !zone.Add(next))
                    continue;

                open.Enqueue(next);
            }
        }

        return zone;
    }

    private void BuildStage(UwStage stage, int step)
    {
        _stageZones.Clear();
        BuildStageZone(stage, step, UwTeam.Surface, step, 2);
        BuildStageZone(stage, step, UwTeam.Deep, 2, 1);
    }

    private void BuildStageZone(UwStage stage, int step, UwTeam owner, int seedStep, int enemyStep)
    {
        var enemy = UwJobs.Opposite(owner);
        EntityUid? gridUid = null;
        var seed = Vector2.Zero;
        var spawns = EntityQueryEnumerator<UwStageSpawnComponent, TransformComponent>();
        while (spawns.MoveNext(out _, out var spawn, out var xform))
        {
            if (spawn.Stage != stage || spawn.Team != owner || spawn.Step != seedStep)
                continue;

            gridUid = xform.GridUid;
            seed = _transform.GetWorldPosition(xform);
        }

        if (gridUid is not { } uid || !TryComp<MapGridComponent>(uid, out var grid))
        {
            Log.Error($"Underground Wars: no {owner} spawn {seedStep} on {stage}");
            return;
        }

        var markers = new HashSet<Vector2i>();
        var boundaries = EntityQueryEnumerator<UwBoundaryComponent, TransformComponent>();
        while (boundaries.MoveNext(out _, out var boundary, out var xform))
        {
            if (boundary.Team == owner && boundary.Step == step && xform.GridUid == uid)
                markers.Add(_maps.WorldToTile(uid, grid, _transform.GetWorldPosition(xform)));
        }

        if (markers.Count == 0)
            return;

        var zone = Flood(uid, grid, _maps.WorldToTile(uid, grid, seed), markers);

        var others = EntityQueryEnumerator<UwStageSpawnComponent, TransformComponent>();
        while (others.MoveNext(out _, out var spawn, out var xform))
        {
            if (spawn.Stage != stage || spawn.Team != enemy || spawn.Step != enemyStep || xform.GridUid != uid)
                continue;

            if (zone.Contains(_maps.WorldToTile(uid, grid, _transform.GetWorldPosition(xform))))
            {
                Log.Error($"Underground Wars: the {owner} boundary {step} on {stage} has a gap");
                return;
            }
        }

        zone.UnionWith(markers);
        _stageZones[enemy] = (uid, zone);
    }
}

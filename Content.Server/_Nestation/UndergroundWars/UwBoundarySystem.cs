// Nestation New City CC BY-NC 3.0
using System.Numerics;
using System.Linq;
using Content.Server.Chat.Managers;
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
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan ReturnTime = TimeSpan.FromSeconds(5);
    private static readonly Vector2i[] Steps = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _threshold = default!;
    [Dependency] private UwRoundSystem _round = default!;
    [Dependency] private UwTeamSystem _team = default!;

    private readonly Dictionary<UwTeam, (EntityUid Grid, HashSet<Vector2i> Tiles)> _zones = new();
    private Dictionary<EntityUid, TimeSpan> _deadlines = new();
    private (UwStage Stage, int Step) _stageBuilt;
    private TimeSpan _next;
    private bool _built;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _zones.Clear();
            _stageBuilt = default;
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

        if (_round.Phase == UwPhase.Siege)
        {
            if (_stageBuilt != (_round.Stage, _round.Step))
            {
                _stageBuilt = (_round.Stage, _round.Step);
                _zones.Clear();
                BuildStage(_round.Stage, _round.Step);
            }
        }
        else if (!_built)
        {
            Build();
        }

        if (_zones.Count == 0)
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

            var forbidden = _round.Phase == UwPhase.Assault ? _round.Attacker : UwJobs.Opposite(team);
            if (!Inside(forbidden, xform))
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

    private bool Inside(UwTeam zone, TransformComponent xform)
    {
        return _zones.TryGetValue(zone, out var area)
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

    private bool IsWall(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        return _maps.GetAnchoredEntities(gridUid, grid, tile)
            .Any(uid => MetaData(uid).EntityPrototype?.ID is { } id && (id.Contains("Wall") || id.Contains("Rock")));
    }

    private HashSet<Vector2i> Flood(
        EntityUid uid,
        MapGridComponent grid,
        Vector2i origin,
        HashSet<Vector2i> markers,
        bool stopAtWalls = false)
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
                    || stopAtWalls && IsWall(uid, grid, next)
                    || !zone.Add(next))
                    continue;

                open.Enqueue(next);
            }
        }

        return zone;
    }

    private void Build()
    {
        Build(UwTeam.Deep, 0, Starts(UwSpawnKind.DeepStart), Starts(UwSpawnKind.SurfaceStart));
        Build(UwTeam.Surface, 0, Starts(UwSpawnKind.SurfaceStart), Starts(UwSpawnKind.DeepStart));
    }

    private void BuildStage(UwStage stage, int step)
    {
        Build(UwTeam.Deep, step, Starts(stage, UwTeam.Deep, step, 2), Starts(stage, UwTeam.Surface, step, step));
        Build(UwTeam.Surface, step, Starts(stage, UwTeam.Surface, step, step), Starts(stage, UwTeam.Deep, step, step));
    }

    private List<(EntityUid Grid, Vector2 Position)> Starts(UwSpawnKind kind)
    {
        var starts = new List<(EntityUid Grid, Vector2 Position)>();
        var query = EntityQueryEnumerator<UwSpawnMarkerComponent, TransformComponent>();
        while (query.MoveNext(out _, out var spawn, out var xform))
        {
            if (spawn.Kind == kind && xform.GridUid is { } grid)
                starts.Add((grid, _transform.GetWorldPosition(xform)));
        }

        return starts;
    }

    private List<(EntityUid Grid, Vector2 Position)> Starts(UwStage stage, UwTeam team, int step, int other)
    {
        var starts = new List<(EntityUid Grid, Vector2 Position)>();
        var query = EntityQueryEnumerator<UwStageSpawnComponent, TransformComponent>();
        while (query.MoveNext(out _, out var spawn, out var xform))
        {
            if (spawn.Stage == stage && spawn.Team == team && (spawn.Step == step || spawn.Step == other) && xform.GridUid is { } grid)
                starts.Add((grid, _transform.GetWorldPosition(xform)));
        }

        return starts;
    }

    private void Build(
        UwTeam team,
        int step,
        List<(EntityUid Grid, Vector2 Position)> starts,
        List<(EntityUid Grid, Vector2 Position)> enemies)
    {
        var lines = new Dictionary<EntityUid, HashSet<Vector2i>>();
        var query = EntityQueryEnumerator<UwBoundaryComponent, TransformComponent>();
        while (query.MoveNext(out _, out var boundary, out var xform))
        {
            if (boundary.Team != team || boundary.Step != step || xform.GridUid is not { } found
                || !TryComp<MapGridComponent>(found, out var foundGrid))
                continue;

            if (!lines.TryGetValue(found, out var line))
                lines[found] = line = new HashSet<Vector2i>();

            line.Add(_maps.WorldToTile(found, foundGrid, _transform.GetWorldPosition(xform)));
        }

        foreach (var (uid, markers) in lines)
        {
            if (!TryComp<MapGridComponent>(uid, out var grid))
                continue;

            _built = true;
            var targets = enemies
                .Where(e => e.Grid == uid)
                .Select(e => _maps.WorldToTile(uid, grid, e.Position))
                .ToList();

            var zone = new HashSet<Vector2i>(markers);
            var closed = false;
            foreach (var start in starts.Where(e => e.Grid == uid))
            {
                var origin = _maps.WorldToTile(uid, grid, start.Position);
                var area = Flood(uid, grid, origin, markers);
                if (targets.Any(area.Contains))
                    area = Flood(uid, grid, origin, markers, true);

                if (targets.Any(area.Contains))
                    continue;

                zone.UnionWith(area);
                closed = true;
            }

            if (!closed)
            {
                var error = $"Underground Wars: the {team} boundary {step} is not closed, only its markers work";
                Log.Error(error);
                _chat.SendAdminAlert(error);
            }

            _zones[team] = (uid, zone);
        }
    }
}

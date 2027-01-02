// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.Pain;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.GameTicking;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Spawners.EntitySystems;
using Content.Shared.Station.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwSpawnSystem : EntitySystem
{
    [Dependency] private StationSystem _station = default!;
    [Dependency] private StationSpawningSystem _stationSpawning = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private UwTeamSystem _team = default!;
    [Dependency] private UwRoundSystem _round = default!;
    [Dependency] private UwBoundSystem _bound = default!;
    [Dependency] private UwMineSystem _mines = default!;
    [Dependency] private UwSandbagSystem _sandbags = default!;
    [Dependency] private UwSiegeSystem _siege = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerSpawningEvent>(
            OnSpawning,
            before: new[] { typeof(ContainerSpawnPointSystem), typeof(ArrivalsSystem), typeof(SpawnPointSystem) });
    }

    private void OnSpawning(PlayerSpawningEvent args)
    {
        if (args.SpawnResult != null || args.Job == null)
            return;

        var team = UwJobs.TeamOf(args.Job.Value.Id);
        if (team == UwTeam.None)
            return;

        var startKind = team == UwTeam.Deep ? UwSpawnKind.DeepStart : UwSpawnKind.SurfaceStart;
        var useCaptured = _round.Phase != UwPhase.Capture && team == _round.Attacker;

        List<EntityCoordinates> positions;
        if (_round.Phase is UwPhase.Transition or UwPhase.Siege)
        {
            positions = _siege.Spawns(_round.Stage, team, _round.Step);
        }
        else
        {
            positions = useCaptured
                ? Collect(UwSpawnKind.Captured, args.Station)
                : new List<EntityCoordinates>();

            if (positions.Count == 0)
                positions = Collect(startKind, args.Station);

            if (positions.Count == 0)
                positions = Collect(startKind, null);
        }

        if (positions.Count == 0)
        {
            Log.Error($"No Underground Wars spawn marker found for job {args.Job} (team {team}).");
            return;
        }

        var mob = _stationSpawning.SpawnPlayerMob(
            _random.Pick(positions),
            args.Job,
            args.HumanoidCharacterProfile,
            args.Station);

        RemComp<PainComponent>(mob);
        _team.GiveKpd(mob, team);
        EnsureComp<UwClassComponent>(mob).JobId = args.Job.Value.Id;
        _bound.BindAll(mob);

        if (args.Job.Value.Id.EndsWith("Miner", StringComparison.Ordinal))
            _mines.Grant(mob);

        if (args.Job.Value.Id.EndsWith("Engineer", StringComparison.Ordinal))
            _sandbags.Grant(mob);

        args.SpawnResult = mob;
    }

    private List<EntityCoordinates> Collect(UwSpawnKind kind, EntityUid? station)
    {
        var result = new List<EntityCoordinates>();

        var query = EntityQueryEnumerator<UwSpawnMarkerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var marker, out var xform))
        {
            if (marker.Kind != kind)
                continue;

            if (station != null && _station.GetOwningStation(uid, xform) != station)
                continue;

            result.Add(xform.Coordinates);
        }

        return result;
    }
}

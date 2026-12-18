// Nestation New City CC BY-NC 3.0
using Robust.Shared.Random;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Content.Shared.Preferences;
using Content.Shared.SSDIndicator;
using Content.Shared.Speech.Components;
using Robust.Shared.Map;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private void OnSpawnerMapInit(EntityUid uid, ResidentSpawnerComponent comp, MapInitEvent args)
    {
        comp.NextSpawn = _timing.CurTime + TimeSpan.FromSeconds(2);
    }

    private void UpdateSpawners(TimeSpan now)
    {
        var max = _cfg.GetCVar(ResidentCVars.MaxCount);
        var total = Count<ResidentComponent>();

        var query = EntityQueryEnumerator<ResidentSpawnerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var spawner, out var xform))
        {
            if (now < spawner.NextSpawn)
                continue;

            spawner.Spawned.RemoveWhere(entity => !Exists(entity) || !_mobState.IsAlive(entity));

            var filling = spawner.Spawned.Count + 1 < spawner.Count;
            spawner.NextSpawn = now + TimeSpan.FromSeconds(filling ? 1.5f : spawner.Interval);

            if (!spawner.Respawn && spawner.TotalSpawned >= spawner.Count)
                continue;

            if (spawner.Spawned.Count >= spawner.Count || total >= max)
                continue;

            var spawned = SpawnResident(spawner, xform.Coordinates, uid);
            if (spawned == null)
                continue;

            spawner.Spawned.Add(spawned.Value);
            spawner.TotalSpawned++;
            total++;
        }
    }

    public EntityUid? SpawnResident(ResidentSpawnerComponent spawner, EntityCoordinates origin, EntityUid? spawnerUid)
    {
        var species = PickSpecies(spawner.Species);
        var profile = HumanoidCharacterProfile.RandomWithSpecies(species);

        if (!_proto.TryIndex<SpeciesPrototype>(profile.Species, out var speciesProto))
            return null;

        var comp = new ResidentComponent();
        var female = profile.Sex == Sex.Female;
        ResidentBioGenerator.Fill(_random, comp, profile.Name, Loc.GetString(speciesProto.Name), profile.Age, female);
        profile = profile.WithFlavorText(comp.Bio.Short);

        if (spawner.Routes.Count > 0)
            comp.Route = _random.Pick(spawner.Routes);

        comp.Shuffle = spawner.Shuffle;

        var coords = PickSpawnPoint(origin, spawner.Radius);
        var uid = _spawning.SpawnPlayerMob(coords, spawner.Job, profile, null);

        comp.Spawner = spawnerUid;
        comp.NextThink = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0.5f, 3f));
        comp.NextCraving = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(20f, 120f));
        comp.NextDrink = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(30f, 150f));
        comp.NextCuriosity = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(10f, 40f));
        AddComp(uid, comp);

        RemComp<SSDIndicatorComponent>(uid);
        EnsureComp<InputMoverComponent>(uid);
        EnsureComp<MobMoverComponent>(uid);
        EnsureComp<ActiveNPCComponent>(uid);
        EnsureComp<ActiveListenerComponent>(uid);
        _faction.AddFaction(uid, OwnFaction);

        if (spawner.Cadet)
            SetupCadet(uid, comp, spawner);

        return uid;
    }

    private string PickSpecies(Dictionary<string, float> weights)
    {
        var total = 0f;
        foreach (var (id, weight) in weights)
        {
            if (_proto.HasIndex<SpeciesPrototype>(id))
                total += weight;
        }

        if (total <= 0f)
            return HumanoidCharacterProfile.DefaultSpecies;

        var roll = _random.NextFloat(0f, total);
        foreach (var (id, weight) in weights)
        {
            if (!_proto.HasIndex<SpeciesPrototype>(id))
                continue;

            roll -= weight;
            if (roll <= 0f)
                return id;
        }

        return HumanoidCharacterProfile.DefaultSpecies;
    }

    private EntityCoordinates PickSpawnPoint(EntityCoordinates origin, float radius)
    {
        var map = _transform.ToMapCoordinates(origin);

        for (var i = 0; i < 8; i++)
        {
            var offset = _random.NextVector2(radius);
            if (TryResolveFloor(map.MapId, map.Position + offset, out var coords))
                return coords;
        }

        return origin;
    }
}

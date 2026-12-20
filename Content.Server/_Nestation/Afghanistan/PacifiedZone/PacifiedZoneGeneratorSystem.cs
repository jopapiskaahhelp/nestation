// Nestation New City CC BY-NC 3.0
// Adapted from Afgan14 (taken from Afgan14; original license applies).
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Content.Shared.Roles.Jobs;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.Afghanistan.PacifiedZone;

public sealed class PacifiedZoneGeneratorSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly IGameTiming _gameTiming = default!;
    [Dependency] private readonly SharedMindSystem _mindSystem = default!;
    [Dependency] private readonly SharedJobSystem _jobSystem = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PacifiedZoneGeneratorComponent, ComponentInit>(OnComponentInit);
        SubscribeLocalEvent<PacifiedZoneGeneratorComponent, ComponentShutdown>(OnComponentShutdown);
    }

    private void OnComponentInit(EntityUid uid, PacifiedZoneGeneratorComponent component, ComponentInit args)
    {
        UpdatePacifiedState(uid, component);
    }

    private void OnComponentShutdown(EntityUid uid, PacifiedZoneGeneratorComponent component, ComponentShutdown args)
    {
        foreach (var entity in component.TrackedEntities)
        {
            if (TerminatingOrDeleted(entity))
                continue;

            RemComp<PacifiedComponent>(entity);
            RemComp<PacifiedByZoneComponent>(entity);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var genQuery = AllEntityQuery<PacifiedZoneGeneratorComponent>();
        while (genQuery.MoveNext(out var genUid, out var component))
        {
            if (_gameTiming.CurTime < component.NextUpdate)
                continue;

            UpdatePacifiedState(genUid, component);
        }
    }

    private void UpdatePacifiedState(EntityUid genUid, PacifiedZoneGeneratorComponent component)
    {
        var newEntities = new List<EntityUid>();
        var inRange = _lookup.GetEntitiesInRange<HumanoidProfileComponent>(Transform(genUid).Coordinates, component.Radius);

        foreach (var humanoid in inRange)
        {
            var humanoidUid = humanoid.Owner;

            // Players with an immune role are never pacified.
            if (!_mindSystem.TryGetMind(humanoidUid, out var mindId, out _))
                continue;

            _jobSystem.MindTryGetJobId(mindId, out var jobId);

            if (jobId != null && component.ImmuneRoles.Contains(jobId.Value))
                continue;

            if (component.TrackedEntities.Contains(humanoidUid))
            {
                // Still in the zone.
                newEntities.Add(humanoidUid);
                component.TrackedEntities.Remove(humanoidUid);
            }
            else
            {
                // Already pacified (by another zone or naturally), skip.
                if (HasComp<PacifiedComponent>(humanoidUid))
                    continue;

                AddComp<PacifiedComponent>(humanoidUid);
                AddComp<PacifiedByZoneComponent>(humanoidUid);
                newEntities.Add(humanoidUid);
            }
        }

        // Anything left over has left the zone.
        foreach (var left in component.TrackedEntities)
        {
            if (TerminatingOrDeleted(left))
                continue;

            RemComp<PacifiedComponent>(left);
            RemComp<PacifiedByZoneComponent>(left);
        }

        component.TrackedEntities = newEntities;
        component.NextUpdate = _gameTiming.CurTime + component.UpdateInterval;
    }
}

// Nestation New City CC BY-NC 3.0
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.Events;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Nutrition;
using Content.Shared.Zombies;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private enum DoseKind : byte
    {
        Neutral,
        Healing,
        Harmful,
    }

    private DoseKind ClassifyContents(EntityUid item)
    {
        var total = 0;
        var medicine = 0;
        var harmful = false;

        if (TryComp<SolutionManagerComponent>(item, out var manager))
        {
            foreach (var (_, solution) in _solution.EnumerateSolutions((item, manager)))
            {
                foreach (var quantity in solution.Comp.Solution.Contents)
                {
                    if (quantity.Quantity.Float() <= 0f)
                        continue;

                    total++;
                    if (!_proto.TryIndex<ReagentPrototype>(quantity.Reagent.Prototype, out var reagent))
                        continue;

                    if (reagent.Group.Equals("Medicine", StringComparison.OrdinalIgnoreCase))
                        medicine++;
                    else if (reagent.Group.Contains("Toxin", StringComparison.OrdinalIgnoreCase) || reagent.Group.Contains("Narcotic", StringComparison.OrdinalIgnoreCase))
                        harmful = true;
                }
            }
        }

        if (harmful)
            return DoseKind.Harmful;

        return total > 0 && medicine * 2 >= total ? DoseKind.Healing : DoseKind.Neutral;
    }

    private bool NeedsHealing(EntityUid uid)
    {
        return HealthFraction(uid) < 0.95f || IsBleeding(uid);
    }

    private bool CanReact(EntityUid uid, EntityUid giver)
    {
        return giver != uid && !HasComp<ActorComponent>(uid) && !HasComp<ZombieComponent>(uid) && _mobState.IsAlive(uid);
    }

    private void OnTargetInjected(Entity<ResidentComponent> ent, ref TargetBeforeInjectEvent args)
    {
        var uid = ent.Owner;
        var comp = ent.Comp;
        var user = args.EntityUsingInjector;

        if (!CanReact(uid, user) || !OffCooldown(comp, user, "injected", 15f))
            return;

        var dose = ClassifyContents(args.UsedInjector);
        var relation = Relate(comp, user);

        if (dose == DoseKind.Healing && NeedsHealing(uid))
        {
            relation.Affinity = Math.Min(100f, relation.Affinity + 15f);
            if (_random.Prob(0.75f))
                Respond(uid, comp, "inject-heal", user, 0f, Stimulus.Noise);

            return;
        }

        var friend = relation.Affinity >= 30f;
        var harmful = dose == DoseKind.Harmful;
        relation.Affinity = Math.Max(-100f, relation.Affinity - (harmful ? 40f : friend ? 5f : 20f));

        if (_random.Prob(0.85f))
            Respond(uid, comp, harmful ? "inject-bad" : "inject-unneeded", user, harmful ? 0.5f : friend ? 0f : 0.2f, friend && !harmful ? Stimulus.Noise : Stimulus.Attacked);
    }

    private void OnAttemptIngested(Entity<ResidentComponent> ent, ref AttemptIngestEvent args)
    {
        var uid = ent.Owner;
        var comp = ent.Comp;
        var user = args.User;

        if (!args.Ingest || !CanReact(uid, user) || !OffCooldown(comp, user, "force-fed", 20f))
            return;

        var dose = ClassifyContents(args.Ingested);
        var relation = Relate(comp, user);
        var friend = relation.Affinity >= 30f;
        var hungry = comp.HungerRatio < 0.5f || comp.ThirstRatio < 0.5f;

        if (dose == DoseKind.Healing && NeedsHealing(uid))
        {
            relation.Affinity = Math.Min(100f, relation.Affinity + 10f);
            if (_random.Prob(0.75f))
                Respond(uid, comp, "inject-heal", user, 0f, Stimulus.Noise);

            return;
        }

        if (dose == DoseKind.Neutral && (hungry || friend))
        {
            relation.Affinity = Math.Min(100f, relation.Affinity + 4f);
            if (_random.Prob(0.5f))
                Respond(uid, comp, "feed-ok", user, 0f, Stimulus.Noise);

            return;
        }

        var harmful = dose == DoseKind.Harmful;
        relation.Affinity = Math.Max(-100f, relation.Affinity - (harmful ? 40f : 15f));

        if (_random.Prob(0.85f))
            Respond(uid, comp, harmful ? "feed-poison" : "feed-bad", user, harmful ? 0.5f : 0.2f, Stimulus.Attacked);
    }
}

// Nestation New City CC BY-NC 3.0
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Body.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private float? Ratio(Entity<SatiationComponent> ent, ProtoId<SatiationTypePrototype> type)
    {
        if (_satiation.GetValueOrNull(ent, type) is not { } value)
            return null;

        if (_satiation.GetMaximumValue(ent, type) is not { } max || max <= 0)
            return null;

        return Math.Clamp(value / max, 0f, 1f);
    }

    private static int Stage(float ratio)
    {
        return ratio < 0.25f ? 2 : ratio < 0.5f ? 1 : 0;
    }

    private bool IsBleeding(EntityUid uid)
    {
        return TryComp<BloodstreamComponent>(uid, out var blood) && blood.BleedAmount > 0f;
    }

    private bool WantsFood(ResidentComponent comp)
    {
        var start = 0.5f
            + (comp.Traits.HasFlag(ResidentTrait.Greedy) ? 0.12f : 0f)
            - (comp.Traits.HasFlag(ResidentTrait.Lazy) ? 0.08f : 0f);

        var limit = comp.Feeding ? 0.72f : start;
        comp.Feeding = comp.HungerRatio < limit || comp.ThirstRatio < limit;
        return comp.Feeding;
    }

    private void UpdateNeeds(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (now < comp.NextNeeds)
            return;

        comp.NextNeeds = now + TimeSpan.FromSeconds(3);

        if (TryComp<Content.Shared.Atmos.Components.FlammableComponent>(uid, out var flammable) && flammable.OnFire && OffCooldown(comp, uid, "on-fire", 8f))
            Respond(uid, comp, "on-fire", null, 1f, Stimulus.Fire);

        if (IsBleeding(uid) && OffCooldown(comp, uid, "bleeding", 20f))
            Respond(uid, comp, "bleeding", null, 0f, Stimulus.Noise);

        UpdateInfection(uid, comp, now);

        if (comp.Healing && HealthFraction(uid) >= 0.9f)
        {
            comp.Healing = false;
            Respond(uid, comp, "heal-done", null, 0f, Stimulus.Noise);
        }

        if (!TryComp<SatiationComponent>(uid, out var satiation))
            return;

        var ent = new Entity<SatiationComponent>(uid, satiation);

        if (Ratio(ent, SatiationSystem.Hunger) is { } hunger)
        {
            comp.HungerRatio = hunger;
            var stage = Stage(hunger);
            if (stage > comp.HungerStage)
                Respond(uid, comp, stage == 2 ? "starving" : "hungry", null, 0f, Stimulus.Noise);
            else if (stage == 0 && comp.HungerStage > 0)
                Respond(uid, comp, "fed", null, 0f, Stimulus.Noise);

            comp.HungerStage = stage;
        }

        if (Ratio(ent, SatiationSystem.Thirst) is { } thirst)
        {
            comp.ThirstRatio = thirst;
            var stage = Stage(thirst);
            if (stage > comp.ThirstStage)
                Respond(uid, comp, stage == 2 ? "parched" : "thirsty", null, 0f, Stimulus.Noise);
            else if (stage == 0 && comp.ThirstStage > 0)
                Respond(uid, comp, "quenched", null, 0f, Stimulus.Noise);

            comp.ThirstStage = stage;
        }
    }
}

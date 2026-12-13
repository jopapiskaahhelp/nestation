// Nestation New City CC BY-NC 3.0
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private enum RudeTier : byte
    {
        Ask,
        Ignore,
        Hard,
    }

    private static readonly Dictionary<RudeKind, (string Name, string HardId, float Severity, float Affinity)> RudeInfo = new()
    {
        { RudeKind.Mat, ("mat", "rude-mat-hard", 0.2f, -1f) },
        { RudeKind.Insult, ("insult", "rude-insult-hard", 0.5f, -8f) },
        { RudeKind.Parent, ("parent", "rude-parent-hard", 0.8f, -15f) },
        { RudeKind.Filth, ("filth", "rude-filth-hard", 0.9f, -20f) },
        { RudeKind.Wish, ("wish", "rude-wish-hard", 0.7f, -12f) },
        { RudeKind.SloganUa, ("slogan", "rude-ua-hard", 0.1f, 0f) },
        { RudeKind.SloganRu, ("slogan", "rude-ru-hard", 0.1f, 0f) },
        { RudeKind.SloganUssr, ("slogan", "rude-ussr-hard", 0.1f, 0f) },
        { RudeKind.Omega, ("omega", "rude-omega", 0f, 0f) },
    };

    private static bool IsSlogan(RudeKind kind)
    {
        return kind is RudeKind.SloganUa or RudeKind.SloganRu or RudeKind.SloganUssr;
    }

    private RudeTier ChooseRudeTier(ResidentComponent comp, bool friend, bool enemy, RudeKind kind, float severity, int repeats)
    {
        var traits = comp.Traits;

        if (IsSlogan(kind))
        {
            if (repeats >= 3)
                return RudeTier.Ignore;

            if (traits.HasFlag(ResidentTrait.Joker))
                return _random.Prob(0.75f) ? RudeTier.Hard : RudeTier.Ask;

            var hardChance = 0.25f + comp.Sociability * 0.2f
                + (traits.HasFlag(ResidentTrait.Talkative) ? 0.15f : 0f)
                - (traits.HasFlag(ResidentTrait.Quiet) ? 0.2f : 0f)
                - (traits.HasFlag(ResidentTrait.Peaceful) ? 0.1f : 0f);

            var ignoreChance = 0.2f
                + (traits.HasFlag(ResidentTrait.Quiet) ? 0.25f : 0f)
                + (traits.HasFlag(ResidentTrait.Coward) ? 0.15f : 0f)
                + (traits.HasFlag(ResidentTrait.Peaceful) ? 0.1f : 0f);

            var roll = _random.NextFloat();
            if (roll < hardChance)
                return RudeTier.Hard;

            return roll < hardChance + ignoreChance ? RudeTier.Ignore : RudeTier.Ask;
        }

        if (friend)
            return repeats >= 3 ? RudeTier.Ignore : RudeTier.Ask;

        var hard = comp.Aggression * 0.5f + comp.Courage * 0.25f + severity * 0.4f + repeats * 0.1f
            + (traits.HasFlag(ResidentTrait.Aggressive) ? 0.2f : 0f)
            + (traits.HasFlag(ResidentTrait.Grumpy) ? 0.1f : 0f)
            - (traits.HasFlag(ResidentTrait.Peaceful) ? 0.3f : 0f)
            - (traits.HasFlag(ResidentTrait.Coward) ? 0.2f : 0f)
            + (enemy ? 0.15f : 0f)
            + _random.NextFloat(-0.1f, 0.1f);

        if (hard >= 0.62f)
            return RudeTier.Hard;

        var ignoreWeight = 0.25f
            + (traits.HasFlag(ResidentTrait.Quiet) ? 0.2f : 0f)
            + (traits.HasFlag(ResidentTrait.Coward) ? 0.2f : 0f)
            + (traits.HasFlag(ResidentTrait.Peaceful) ? 0.1f : 0f)
            - comp.Aggression * 0.2f;

        if (repeats >= 2 || _random.Prob(Math.Clamp(ignoreWeight, 0.05f, 0.9f)))
            return RudeTier.Ignore;

        return RudeTier.Ask;
    }

    private float RudeAttackChance(EntityUid uid, ResidentComponent comp, float severity, bool enemy, int repeats)
    {
        if (HealthFraction(uid) < 0.4f)
            return 0f;

        var traits = comp.Traits;
        var chance = severity * 0.2f + comp.Aggression * 0.3f + comp.Courage * 0.1f + repeats * 0.05f
            + (traits.HasFlag(ResidentTrait.Aggressive) ? 0.2f : 0f)
            + (traits.HasFlag(ResidentTrait.Grumpy) ? 0.05f : 0f)
            + (enemy ? 0.1f : 0f)
            - (traits.HasFlag(ResidentTrait.Peaceful) ? 0.25f : 0f)
            - (traits.HasFlag(ResidentTrait.Coward) ? 0.25f : 0f);

        return Math.Clamp(chance, 0f, 0.75f);
    }

    private void FaceAndPause(EntityUid uid, ResidentComponent comp, EntityUid source, TimeSpan now)
    {
        if (comp.State == ResidentState.Flee || comp.State == ResidentState.Fight)
            return;

        if (!IsObstacleBusy(uid))
            StopMoving(uid);

        FaceToward(uid, source);
        ReleasePose(uid, comp);
        comp.State = ResidentState.Observe;
        comp.PauseUntil = now + TimeSpan.FromSeconds(_random.NextFloat(4f, 7f));
    }

    private void HandleRude(EntityUid uid, ResidentComponent comp, EntityUid source, ResidentRelation relation, RudeKind kind, string sourceName, TimeSpan now)
    {
        if (kind == RudeKind.Omega)
        {
            if (OffCooldown(comp, source, "rude-Omega", 3f))
            {
                FaceAndPause(uid, comp, source, now);
                Schedule(comp, "rude-omega", sourceName, string.Empty, _random.NextFloat(0.5f, 1.2f));
            }

            return;
        }

        var info = RudeInfo[kind];
        var political = IsSlogan(kind);
        var logId = $"rude-{kind}";

        LogInteraction(relation, logId, now);
        var repeats = political
            ? CountRecent(relation, now, 60f, other => other == logId)
            : CountRecent(relation, now, 90f, other => other.StartsWith("rude-") && !other.StartsWith("rude-Slogan"));

        if (!OffCooldown(comp, source, logId, 3f))
            return;

        var friend = relation.Affinity >= 30f;
        var enemy = relation.Affinity <= -20f;
        relation.Affinity = Math.Clamp(relation.Affinity + info.Affinity, -100f, 100f);
        Remember(comp, logId, RudeMemoryText(kind, sourceName), source, 1f + info.Severity * 3f);

        switch (ChooseRudeTier(comp, friend, enemy, kind, info.Severity, repeats))
        {
            case RudeTier.Ask:
            {
                FaceAndPause(uid, comp, source, now);

                var askId = $"rude-{info.Name}-ask";
                if (friend && HasPhrase(askId + "-friend"))
                    askId += "-friend";

                Schedule(comp, askId, sourceName, string.Empty, _random.NextFloat(0.6f, 1.4f));
                break;
            }
            case RudeTier.Ignore:
            {
                var withdraw = !political && repeats >= 2;

                comp.Muted[source] = now + TimeSpan.FromSeconds(_random.NextFloat(45f, 90f));

                if (_random.Prob(0.6f))
                    Schedule(comp, $"rude-{info.Name}-ignore", sourceName, string.Empty, _random.NextFloat(0.5f, 1.2f));

                if (withdraw || _random.Prob(0.7f))
                    Execute(uid, comp, Reaction.Avoid, source, now);

                if (withdraw)
                {
                    comp.Evading = source;
                    comp.EvadeUntil = now + TimeSpan.FromSeconds(35);
                    comp.EvadeLast = now;
                    comp.EvadeChase = -1.5f;
                }

                break;
            }
            default:
            {
                Schedule(comp, info.HardId, sourceName, string.Empty, _random.NextFloat(0.3f, 0.9f));

                if (!political && !friend && _random.Prob(RudeAttackChance(uid, comp, info.Severity, enemy, repeats)))
                {
                    comp.Evading = null;
                    comp.Muted.Remove(source);
                    StartFight(uid, comp, source, now);
                }
                else
                {
                    FaceAndPause(uid, comp, source, now);
                }

                break;
            }
        }
    }

    private void HandleEvade(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (comp.Evading is not { } source)
            return;

        if (now > comp.EvadeUntil || !Exists(source) || !_mobState.IsAlive(source) || comp.State == ResidentState.Fight)
        {
            comp.Evading = null;
            comp.EvadeChase = 0f;
            return;
        }

        var dt = Math.Clamp((float) (now - comp.EvadeLast).TotalSeconds, 0f, 1.5f);
        comp.EvadeLast = now;

        var sourceXform = Transform(source);
        if (sourceXform.MapID != xform.MapID)
        {
            comp.EvadeChase = 0f;
            return;
        }

        var distance = (_transform.GetWorldPosition(sourceXform) - _transform.GetWorldPosition(xform)).Length();

        if (distance <= 3.5f)
            comp.EvadeChase += dt * (distance <= 1.8f ? 2f : 1f);
        else
            comp.EvadeChase = Math.Max(-1.5f, comp.EvadeChase - dt * (distance > 7f ? 2f : 0.5f));

        if (comp.EvadeChase < 4f)
            return;

        comp.Evading = null;
        comp.EvadeChase = 0f;
        comp.Muted.Remove(source);

        Say(uid, comp, "rude-chase", NameOf(source), force: true);

        if (HealthFraction(uid) < 0.35f)
            StartFlee(uid, comp, source, now);
        else
            StartFight(uid, comp, source, now);
    }
}

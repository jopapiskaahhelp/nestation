// Nestation New City CC BY-NC 3.0
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Throwing;
using Robust.Shared.Random;
using Robust.Shared.Player;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private static readonly HashSet<string> HarmIds = new()
    {
        "attacked-person", "pulled-start", "stolen-item", "inject-bad", "feed-poison", "feed-bad", "inject-unneeded", "thrown-hit",
    };

    private static readonly HashSet<string> HelpIds = new()
    {
        "inject-heal", "feed-ok", "pulled-friend",
    };

    private static readonly HashSet<string> PositiveSpeech = new()
    {
        "hear-greet", "hear-compliment", "hear-thanks", "hear-cheer", "hear-flirt", "hear-love", "hear-welcome", "hear-miss",
        "hear-nice-to-meet", "hear-congrats", "hear-hug", "hear-trust", "hear-offer-gift", "hear-offer-help", "hear-agree",
    };

    private static readonly HashSet<string> NegativeSpeech = new()
    {
        "hear-insult", "hear-threat", "hear-hate", "hear-accuse", "hear-lie", "hear-distrust", "hear-swear", "hear-quiet",
        "hear-leave-me", "hear-disagree",
    };

    private static readonly HashSet<string> OrderSpeech = new()
    {
        "hear-threat", "hear-surrender", "hear-drop-weapon", "hear-arrest", "hear-order-stop", "hear-search",
    };

    private static bool IsShout(string raw)
    {
        var letters = 0;
        var upper = 0;
        var exclamations = 0;
        foreach (var c in raw)
        {
            if (c == '!')
                exclamations++;

            if (!char.IsLetter(c))
                continue;

            letters++;
            if (char.IsUpper(c))
                upper++;
        }

        return exclamations >= 3 || (letters >= 5 && upper * 10 >= letters * 7);
    }

    private static void LogInteraction(ResidentRelation relation, string id, TimeSpan now)
    {
        relation.Log.Add((now, id));
        relation.Log.RemoveAll(entry => now - entry.At > TimeSpan.FromSeconds(180));
        if (relation.Log.Count > 16)
            relation.Log.RemoveAt(0);
    }

    private static int CountRecent(ResidentRelation relation, TimeSpan now, float seconds, Func<string, bool> match)
    {
        var count = 0;
        foreach (var (at, id) in relation.Log)
        {
            if (now - at <= TimeSpan.FromSeconds(seconds) && match(id))
                count++;
        }

        return count;
    }

    private bool IsArmedAndReady(EntityUid uid)
    {
        return ArmedId(uid) != null && _combat.IsInCombatMode(uid);
    }

    private bool ApplyExtraSpeech(EntityUid uid, ResidentComponent comp, EntityUid source, string id, ResidentRelation relation, string sourceName, TimeSpan now)
    {
        if (ResidentCatalogExtra.Effects.TryGetValue(id, out var effect))
        {
            relation.Affinity = Math.Clamp(relation.Affinity + effect.Affinity, -100f, 100f);
            relation.Fear = Math.Clamp(relation.Fear + effect.Fear, 0f, 1f);
        }

        LogInteraction(relation, id, now);

        var combo = DetectCombo(uid, comp, source, relation, id, now);
        if (combo == null || !OffCooldown(comp, source, combo, 30f))
            return false;

        ExecuteCombo(uid, comp, source, relation, combo, sourceName, now);
        return true;
    }

    private string? DetectCombo(EntityUid uid, ResidentComponent comp, EntityUid source, ResidentRelation relation, string id, TimeSpan now)
    {
        var harm = CountRecent(relation, now, 45f, HarmIds.Contains);
        var help = CountRecent(relation, now, 120f, HelpIds.Contains);
        var positive = CountRecent(relation, now, 30f, PositiveSpeech.Contains);

        if (id == "hear-sorry" && harm > 0)
            return relation.Affinity > -40f ? "combo-forgive" : "combo-no-forgive";

        if (id == "hear-insult" && help > 0)
            return "combo-ungrateful";

        if (NegativeSpeech.Contains(id) && harm > 0)
            return "combo-pile-on";

        if (OrderSpeech.Contains(id) && IsArmedAndReady(source))
            return comp.Courage < 0.45f ? "combo-armed-order" : "combo-armed-defy";

        if (!IntentDanger.ContainsKey(id) && !ResidentCatalogExtra.Danger.ContainsKey(id) && CountRecent(relation, now, 25f, other => other == id) >= 3)
            return "combo-pester";

        if (PositiveSpeech.Contains(id) && positive >= 3)
            return comp.Sociability >= 0.5f ? "combo-charmed" : "combo-suspicious";

        if (id == "hear-offer-gift" && (comp.HungerRatio < 0.5f || comp.ThirstRatio < 0.5f))
            return "combo-hungry-gift";

        if (id == "hear-ask-favor")
            return relation.Affinity >= 30f ? "combo-favor-yes" : relation.Affinity <= -10f ? "combo-favor-no" : null;

        if (id == "hear-joke" && CountRecent(relation, now, 25f, other => other == "thrown-hit") > 0)
            return "combo-prank-laugh";

        if (id == "hear-joke" && comp.Traits.HasFlag(ResidentTrait.Joker))
            return "combo-joke-duet";

        if (id == "hear-drink" && comp.Traits.HasFlag(ResidentTrait.Drinker) && relation.Affinity > -10f)
            return "combo-cheers";

        if (id == "hear-pray" && comp.Traits.HasFlag(ResidentTrait.Pious))
            return "combo-pious-bond";

        if ((id == "hear-medic" || id == "hear-offer-help") && HealthFraction(uid) < 0.7f)
            return "combo-hurt-help";

        if (id is "hear-love" or "hear-flirt" or "hear-kiss" or "hear-hug")
        {
            if (relation.Affinity >= 30f && positive >= 2)
                return "combo-romance";

            if (relation.Affinity < 10f)
                return "combo-awkward";
        }

        return null;
    }

    private void ExecuteCombo(EntityUid uid, ResidentComponent comp, EntityUid source, ResidentRelation relation, string combo, string sourceName, TimeSpan now)
    {
        var affinity = 0f;
        var fear = 0f;
        var danger = 0f;

        switch (combo)
        {
            case "combo-forgive": affinity = 12f; fear = -0.1f; break;
            case "combo-no-forgive": affinity = -3f; break;
            case "combo-ungrateful": affinity = -10f; break;
            case "combo-pile-on": affinity = -5f; fear = 0.1f; danger = 0.3f; break;
            case "combo-armed-order": affinity = -5f; fear = 0.4f; break;
            case "combo-armed-defy": affinity = -8f; fear = 0.1f; danger = 0.3f; break;
            case "combo-pester": affinity = -3f; break;
            case "combo-charmed": affinity = 8f; break;
            case "combo-suspicious": affinity = -2f; break;
            case "combo-hungry-gift": affinity = 6f; break;
            case "combo-favor-yes": affinity = 3f; break;
            case "combo-favor-no": affinity = -4f; break;
            case "combo-joke-duet": affinity = 5f; break;
            case "combo-cheers": affinity = 5f; break;
            case "combo-pious-bond": affinity = 8f; break;
            case "combo-hurt-help": affinity = 5f; break;
            case "combo-romance": affinity = 6f; break;
            case "combo-awkward": affinity = -2f; break;
            case "combo-prank-laugh": affinity = comp.Traits.HasFlag(ResidentTrait.Joker) ? 3f : -2f; break;
        }

        relation.Affinity = Math.Clamp(relation.Affinity + affinity, -100f, 100f);
        relation.Fear = Math.Clamp(relation.Fear + fear, 0f, 1f);

        if (danger > 0f)
        {
            Respond(uid, comp, combo, source, danger, Stimulus.Speech);
            return;
        }

        if (combo == "combo-armed-order")
        {
            if (!IsObstacleBusy(uid))
                StopMoving(uid);

            ReleasePose(uid, comp);
            comp.State = ResidentState.Observe;
            comp.PauseUntil = now + TimeSpan.FromSeconds(6);
        }
        else if (combo == "combo-pester" && relation.Affinity < 40f)
        {
            StartFlee(uid, comp, source, now, false);
        }

        Schedule(comp, combo, sourceName, string.Empty, _random.NextFloat(0.6f, 1.4f), string.Empty);
    }

    private void ExtraSpeechAction(EntityUid uid, ResidentComponent comp, EntityUid source, string id, ResidentRelation relation, TimeSpan now)
    {
        switch (id)
        {
            case "hear-run":
                if (comp.Courage < 0.9f)
                    StartFlee(uid, comp, null, now);

                break;
            case "hear-leave-me":
                if (relation.Affinity < 40f && _random.Prob(0.6f))
                    StartFlee(uid, comp, source, now, false);

                break;
            case "hear-quiet":
                comp.NextSpeech = now + TimeSpan.FromSeconds(25);
                comp.NextSmallTalk = now + TimeSpan.FromSeconds(60);
                break;
            case "hear-sit":
                comp.SitIntent = now + TimeSpan.FromSeconds(25);
                comp.NextSpot = now;
                break;
            case "hear-get-up":
            case "hear-wake":
                if (comp.Seated)
                    comp.DwellUntil = now;

                break;
        }
    }

    private void ActionCombo(EntityUid uid, ResidentComponent comp, EntityUid who, string id, TimeSpan now)
    {
        var relation = Relate(comp, who);
        LogInteraction(relation, id, now);

        string? combo = null;
        if (HarmIds.Contains(id) && CountRecent(relation, now, 180f, HelpIds.Contains) > 0)
            combo = "combo-betrayal";
        else if (HelpIds.Contains(id) && CountRecent(relation, now, 60f, HarmIds.Contains) > 0)
            combo = "combo-mixed";
        else if (HarmIds.Contains(id) && CountRecent(relation, now, 30f, HarmIds.Contains) >= 2)
            combo = "combo-repeat-harm";

        if (combo == null || !OffCooldown(comp, who, combo, 30f))
            return;

        switch (combo)
        {
            case "combo-betrayal":
                relation.Affinity = Math.Max(-100f, relation.Affinity - 30f);
                relation.Fear = Math.Min(1f, relation.Fear + 0.3f);
                break;
            case "combo-mixed":
                relation.Affinity = Math.Min(100f, relation.Affinity + 4f);
                break;
            case "combo-repeat-harm":
                relation.Affinity = Math.Max(-100f, relation.Affinity - 10f);
                relation.Fear = Math.Min(1f, relation.Fear + 0.2f);
                break;
        }

        Schedule(comp, combo, NameOf(who), string.Empty, _random.NextFloat(1.2f, 2.4f), string.Empty);
    }

    private void OnThrownHit(Entity<ResidentComponent> ent, ref ThrowHitByEvent args)
    {
        var uid = ent.Owner;
        var comp = ent.Comp;
        if (args.Component.Thrower is not { } thrower || !CanReact(uid, thrower) || !OffCooldown(comp, thrower, "thrown-hit", 6f))
            return;

        var relation = Relate(comp, thrower);
        var friend = relation.Affinity >= 30f;
        relation.Affinity = Math.Max(-100f, relation.Affinity - (friend ? 2f : 12f));
        Respond(uid, comp, "thrown-hit", thrower, friend ? 0f : 0.2f, friend ? Stimulus.Noise : Stimulus.Attacked);
    }

    private void OnPullStopped(EntityUid uid, ResidentComponent comp, PullStoppedMessage args)
    {
        if (args.PulledUid != uid || HasComp<ActorComponent>(uid) || !_mobState.IsAlive(uid))
            return;

        var puller = args.PullerUid;
        if (comp.PulledBy != puller || !_random.Prob(0.7f))
            return;

        Respond(uid, comp, "pull-released", puller, 0f, Stimulus.Noise);
    }
}

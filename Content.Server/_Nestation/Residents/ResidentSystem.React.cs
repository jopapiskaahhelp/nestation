// Nestation New City CC BY-NC 3.0
using Robust.Shared.Random;
using System.Text.RegularExpressions;
using Content.Shared.Humanoid;
using Content.Shared.Speech;
using Robust.Shared.Player;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private enum Reaction : byte
    {
        None,
        Observe,
        Flee,
        Fight,
        Avoid,
    }

    private static readonly Dictionary<string, float> IntentDanger = new()
    {
        { "hear-threat", 0.3f },
        { "hear-warning", 0.5f },
        { "hear-fire", 0.45f },
        { "hear-help", 0.2f },
        { "hear-medic", 0.1f },
        { "hear-security", 0.2f },
        { "hear-order-stop", 0.1f },
        { "hear-zombie", 0.5f },
    };

    public void Respond(EntityUid uid, ResidentComponent comp, string id, EntityUid? subject, float danger, Stimulus stim, string related = "", string item = "")
    {
        if (!_mobState.IsAlive(uid))
            return;

        var now = _timing.CurTime;
        var subjectName = related != string.Empty
            ? related
            : subject is { } named && Exists(named) ? NameOf(named) : "незнакомец";

        UpdateRelations(comp, id, subject);

        if (subject is { } actor && actor != uid && Exists(actor) && (HarmIds.Contains(id) || HelpIds.Contains(id)))
            ActionCombo(uid, comp, actor, id, now);

        if (TryComp<SecurityCadetComponent>(uid, out var cadetComp) && CadetRespond(uid, comp, cadetComp, id, subject, danger, stim, now))
            return;

        if (ResidentCatalog.Memory.TryGetValue(id, out var memory))
        {
            var weight = stim == Stimulus.Attacked || stim == Stimulus.FriendKilled ? 3f : 1f + danger * 2f;
            Remember(comp, id, memory.Replace("{area}", comp.Area).Replace("{target}", subjectName), subject, weight);
        }

        if (danger > 0f)
        {
            comp.Fear = Math.Min(1f, comp.Fear + danger * (1.2f - comp.Courage) * 0.6f);
            if (danger >= 0.4f)
                comp.AvoidAreas[comp.Area] = now + TimeSpan.FromSeconds(150);
        }

        if (ZombieSightIds.Contains(id))
            MarkZombieSeen(uid, comp, now);
        else if (id == "hear-zombie" && _random.Prob(0.7f))
            HearZombieAlarm(uid, comp, comp.Area, subjectName, now);

        var decision = Decide(uid, comp, id, subject, danger, stim);
        var urgent = danger >= 0.4f
            || stim == Stimulus.Attacked
            || stim == Stimulus.FriendAttacked
            || stim == Stimulus.FriendKilled
            || stim == Stimulus.Fire;

        var chance = urgent ? 1f : stim == Stimulus.Noise ? 0.8f : stim == Stimulus.Alert ? 0.7f : 0.35f + comp.Sociability * 0.5f;
        if (!urgent && comp.Traits.HasFlag(ResidentTrait.Quiet))
            chance *= 0.6f;

        if (stim == Stimulus.Avoid && !OffCooldown(comp, subject ?? uid, "voice-" + id, 60f))
            chance = 0f;

        var spoke = false;
        if (_random.Prob(chance))
            spoke = Say(uid, comp, id, subjectName, item: item, force: urgent);

        if (!spoke && decision == Reaction.Flee && _random.Prob(0.5f))
            Say(uid, comp, "flee-start", force: true);

        Execute(uid, comp, decision, subject, now);
    }

    private void UpdateRelations(ResidentComponent comp, string id, EntityUid? subject)
    {
        if (subject is not { } who || !Exists(who) || !HasComp<HumanoidProfileComponent>(who))
            return;

        switch (id)
        {
            case "attacked-person":
            {
                var relation = Relate(comp, who);
                relation.Affinity = Math.Max(-100f, relation.Affinity - 40f);
                relation.Fear = Math.Min(1f, relation.Fear + 0.4f);
                break;
            }
            case "friend-attacked":
            {
                var relation = Relate(comp, who);
                relation.Affinity = Math.Max(-100f, relation.Affinity - 15f);
                break;
            }
            case "friend-killed":
            {
                var relation = Relate(comp, who);
                relation.Affinity = Math.Max(-100f, relation.Affinity - 50f);
                break;
            }
            case "saw-kill":
            {
                var relation = Relate(comp, who);
                relation.Affinity = Math.Max(-100f, relation.Affinity - 25f);
                relation.Fear = Math.Min(1f, relation.Fear + 0.3f);
                break;
            }
            case "saw-stranger":
            case "saw-resident":
            case "saw-friend":
            {
                var relation = Relate(comp, who);
                relation.Affinity = Math.Min(25f, relation.Affinity + 0.5f);
                break;
            }
        }
    }

    private Reaction Decide(EntityUid uid, ResidentComponent comp, string id, EntityUid? subject, float danger, Stimulus stim)
    {
        if (id.StartsWith("zombie-"))
            return DecideZombie(uid, comp, id, subject);

        var hp = HealthFraction(uid);
        var bravery = comp.Courage * 0.6f
            + hp * 0.25f
            + Math.Min(comp.Allies, 4) * 0.06f
            + (HasMeleeWeapon(uid) ? 0.1f : 0f)
            - comp.Fear * 0.25f;
        var noise = _random.NextFloat(-0.1f, 0.15f);
        var hasSubject = subject is { } s && Exists(s) && _mobState.IsAlive(s);

        if (id == "pulled-start" || id == "stolen-item")
        {
            if (hasSubject && hp > 0.4f && _random.Prob(comp.Aggression * 0.5f + comp.Courage * 0.4f))
                return Reaction.Fight;

            return Reaction.None;
        }

        switch (stim)
        {
            case Stimulus.Attacked:
            {
                if (!hasSubject || hp < 0.35f)
                    return Reaction.Flee;

                if (id == "attacked-person")
                {
                    var chance = comp.Aggression * 0.55f + comp.Courage * 0.45f;
                    return _random.Prob(chance) ? Reaction.Fight : Reaction.Flee;
                }

                if (danger > bravery + noise)
                    return Reaction.Flee;

                return comp.Traits.HasFlag(ResidentTrait.Aggressive) || comp.Courage > 0.65f ? Reaction.Fight : Reaction.Flee;
            }
            case Stimulus.FriendAttacked:
            {
                if (hasSubject && hp > 0.5f && _random.Prob(comp.Courage * 0.7f + comp.Aggression * 0.3f))
                    return Reaction.Fight;

                return comp.Courage < 0.4f ? Reaction.Flee : Reaction.Observe;
            }
            case Stimulus.FriendKilled:
                return hasSubject && hp > 0.5f && comp.Courage > 0.55f ? Reaction.Fight : Reaction.Flee;
            case Stimulus.Fire:
                return Reaction.Flee;
            case Stimulus.Noise:
                if (id == "panic")
                    return Reaction.Flee;

                if (danger < 0.35f)
                    return Reaction.None;

                return danger > bravery * 0.8f + noise ? Reaction.Flee : Reaction.Observe;
            case Stimulus.Avoid:
                return Reaction.Avoid;
            case Stimulus.Seen:
                if (id == "saw-armed-threat")
                    return Reaction.Flee;

                if (danger >= 0.35f)
                {
                    if (danger > bravery + noise)
                        return Reaction.Flee;

                    if (hasSubject && danger < 0.8f && hp > 0.6f && (comp.Traits.HasFlag(ResidentTrait.Aggressive) || comp.Courage > 0.75f))
                        return Reaction.Fight;

                    return Reaction.Observe;
                }

                if (id == "saw-kill")
                    return comp.Courage < 0.55f ? Reaction.Flee : Reaction.Observe;

                return danger > 0f ? Reaction.Observe : Reaction.None;
            case Stimulus.Speech:
                if (id == "hear-threat")
                    return comp.Courage < 0.45f ? Reaction.Flee : Reaction.Observe;

                if (id == "hear-warning" || id == "hear-fire")
                    return danger > bravery * 0.8f + noise ? Reaction.Flee : Reaction.Observe;

                if (id == "hear-order-stop" && comp.Courage < 0.6f)
                    return Reaction.Observe;

                return Reaction.None;
            default:
                return Reaction.None;
        }
    }

    private void Execute(EntityUid uid, ResidentComponent comp, Reaction decision, EntityUid? subject, TimeSpan now)
    {
        switch (decision)
        {
            case Reaction.Flee:
                StartFlee(uid, comp, subject, now);
                break;
            case Reaction.Avoid:
                if (comp.State == ResidentState.Fight || (comp.State == ResidentState.Flee && !comp.Walking))
                    break;

                StartFlee(uid, comp, subject, now, false);
                break;
            case Reaction.Fight:
                if (subject is { } target)
                    StartFight(uid, comp, target, now);
                else
                    StartFlee(uid, comp, null, now);

                break;
            case Reaction.Observe:
                if (comp.State == ResidentState.Flee || comp.State == ResidentState.Fight)
                    break;

                if (!IsObstacleBusy(uid))
                    StopMoving(uid);

                ReleasePose(uid, comp);
                comp.State = ResidentState.Observe;
                comp.PauseUntil = now + TimeSpan.FromSeconds(_random.NextFloat(2f, 5f));
                if (subject is { } look && Exists(look))
                    FaceToward(uid, look);

                break;
        }
    }

    private bool HasMeleeWeapon(EntityUid uid)
    {
        return _melee.TryGetWeapon(uid, out var weapon, out _) && weapon != uid;
    }

    private static readonly Regex WordSplit = new(@"[^\p{L}]+", RegexOptions.Compiled);

    private bool HasPhrase(string id)
    {
        return _loc.TryGetString($"resident-ev-{id}-1", out _);
    }

    private string Variant(ResidentRelation relation, string id)
    {
        var suffix = relation.Affinity >= 30f ? "-friend" : relation.Affinity <= -20f ? "-enemy" : relation.Meetings >= 4 ? "-again" : string.Empty;
        if (suffix != string.Empty && HasPhrase(id + suffix))
            return id + suffix;

        return id;
    }

    private static string Normalize(string text)
    {
        return text.ToLowerInvariant().Replace('ё', 'е');
    }

    private void OnListen(EntityUid uid, ResidentComponent comp, ListenEvent args)
    {
        var source = args.Source;
        if (source == uid || !HasComp<ActorComponent>(source) || HasComp<ActorComponent>(uid) || !_mobState.IsAlive(uid))
            return;

        if (HasComp<ResidentZombieComponent>(uid))
        {
            ZombieHear(_transform.GetMapCoordinates(source), 22f);
            return;
        }

        if (comp.HiddenIn != null)
            return;

        var now = _timing.CurTime;
        var message = Normalize(args.Message);
        var rude = ResidentCatalogRude.Match(message, new HashSet<string>(WordSplit.Split(message)));
        var id = rude != null ? "hear-rude" : "hear-other";
        foreach (var (words, intent) in ResidentCatalog.Intents)
        {
            if (id != "hear-other")
                break;

            var matched = false;
            foreach (var word in words)
            {
                if (!message.Contains(word))
                    continue;

                matched = true;
                break;
            }

            if (!matched)
                continue;

            id = intent;
            break;
        }

        if (id == "hear-other" && ResidentCatalogExtra.Match(message, new HashSet<string>(WordSplit.Split(message))) is { } extra)
            id = extra;

        if (id == "hear-other" && message.Contains('?'))
            id = "hear-question";

        var sourceName = NameOf(source);
        var distance = (_transform.GetWorldPosition(source) - _transform.GetWorldPosition(uid)).Length();

        var first = Normalize(comp.Bio.FirstName);
        var last = Normalize(comp.Bio.LastName);
        var mention = message.Contains(first) || (last != string.Empty && message.Contains(last));

        if (id == "hear-other" && IsShout(args.Message))
            id = "hear-shout";
        else if (id == "hear-other" && mention)
            id = "hear-called";

        var spoken = new HashSet<string>(WordSplit.Split(message));
        var addressWord = false;
        foreach (var word in ResidentCatalog.AddressWords)
        {
            if (!spoken.Contains(word))
                continue;

            addressWord = true;
            break;
        }

        var alarming = id == "hear-help" || id == "hear-warning" || id == "hear-fire" || id == "hear-medic"
            || id == "hear-security" || id == "hear-zombie";
        var addressed = mention || distance <= 3.5f || (addressWord && distance <= 8f) || (distance <= 10f && alarming);
        if (!addressed)
            return;

        if (!alarming && comp.Muted.TryGetValue(source, out var mutedUntil) && mutedUntil > now)
            return;

        var relation = Relate(comp, source);
        relation.LastSeen = now;
        relation.Meetings++;

        if (rude is { } rudeKind)
        {
            HandleRude(uid, comp, source, relation, rudeKind, sourceName, now);
            return;
        }

        switch (id)
        {
            case "hear-greet":
                relation.Affinity = Math.Min(100f, relation.Affinity + 3f);
                break;
            case "hear-compliment":
            case "hear-thanks":
            case "hear-cheer":
                relation.Affinity = Math.Min(100f, relation.Affinity + 6f);
                break;
            case "hear-insult":
                relation.Affinity = Math.Max(-100f, relation.Affinity - 8f);
                break;
            case "hear-threat":
                relation.Affinity = Math.Max(-100f, relation.Affinity - 15f);
                relation.Fear = Math.Min(1f, relation.Fear + 0.3f);
                break;
        }

        if (ApplyExtraSpeech(uid, comp, source, id, relation, sourceName, now))
            return;

        if (ResidentCatalog.Memory.TryGetValue(id, out var memory))
            Remember(comp, id, memory.Replace("{area}", ResidentCatalog.AreaName(comp.Area)).Replace("{target}", sourceName), source, 1f);

        if (IntentDanger.TryGetValue(id, out var danger) || ResidentCatalogExtra.Danger.TryGetValue(id, out danger))
        {
            Respond(uid, comp, id, source, danger, Stimulus.Speech);
            ExtraSpeechAction(uid, comp, source, id, relation, now);
            return;
        }

        if (comp.State != ResidentState.Flee && comp.State != ResidentState.Fight)
        {
            if (!IsObstacleBusy(uid))
                StopMoving(uid);

            FaceToward(uid, source);
            ReleasePose(uid, comp);
            comp.State = ResidentState.Observe;
            comp.PauseUntil = now + TimeSpan.FromSeconds(_random.NextFloat(4f, 7f));
        }

        if (id == "hear-other" && !mention && distance > 2f && !_random.Prob(0.5f))
            return;

        var replyId = Variant(relation, id);
        var area = string.Empty;
        var item = string.Empty;

        switch (id)
        {
            case "hear-where-zombie":
                replyId = comp.ZombieAreas.Count > 0 ? "zombie-remind" : "gossip-none";
                area = LatestZombieArea(comp);
                break;
            case "hear-rumor":
                if (comp.ZombieAware)
                {
                    replyId = "gossip-zombie";
                    area = LatestZombieArea(comp);
                }
                else if (comp.KnownLoot.Count > 0)
                {
                    var known = comp.KnownLoot[^1];
                    replyId = "gossip-loot";
                    item = known.Category;
                    area = known.Area;
                }
                else
                {
                    foreach (var (avoidArea, until) in comp.AvoidAreas)
                    {
                        if (until <= now)
                            continue;

                        replyId = "gossip-danger";
                        area = avoidArea;
                        break;
                    }
                }

                break;
            case "hear-where-weapon":
            case "hear-weapon":
                foreach (var known in comp.KnownLoot)
                {
                    if (!NeedMatchesCategory(NeedKind.Weapon, known.Category))
                        continue;

                    replyId = "loot-weapon-known";
                    item = known.Category;
                    area = known.Area;
                }

                break;
            case "hear-medkit":
                foreach (var known in comp.KnownLoot)
                {
                    if (!NeedMatchesCategory(NeedKind.Medicine, known.Category))
                        continue;

                    replyId = "loot-medicine-known";
                    item = known.Category;
                    area = known.Area;
                }

                break;
            case "hear-loot":
                if (comp.KnownLoot.Count > 0)
                {
                    var known = comp.KnownLoot[^1];
                    replyId = "loot-share";
                    item = known.Category;
                    area = known.Area;
                }

                break;
            case "hear-barricade":
                if (comp.ZombieAware && comp.Courage < 0.75f)
                    SetMode(uid, comp, SurvivalMode.Barricade, now);

                break;
            case "hear-hide":
                if (comp.ZombieAware && comp.Courage < 0.75f)
                    SetMode(uid, comp, SurvivalMode.Hide, now);

                break;
            case "hear-fight-help":
                if (comp.ZombieAware && HasMeleeWeapon(uid) && comp.Courage > 0.4f)
                    SetMode(uid, comp, SurvivalMode.Defend, now);

                break;
        }

        ExtraSpeechAction(uid, comp, source, id, relation, now);
        Schedule(comp, replyId, sourceName, item, _random.NextFloat(0.8f, 1.8f), area);
    }
}

// Nestation New City CC BY-NC 3.0
using Robust.Shared.Random;
using Content.Shared.Atmos.Components;
using Content.Shared.Bed.Sleep;
using Content.Shared.Cuffs.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Projectiles;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private static readonly Dictionary<string, float> HostileDanger = new()
    {
        { "hostile-xeno", 0.7f },
        { "hostile-spider", 0.5f },
        { "hostile-carp", 0.6f },
        { "hostile-dragon", 1f },
        { "hostile-zombie", 0.7f },
        { "hostile-blob", 0.8f },
        { "hostile-bear", 0.7f },
        { "hostile-cobra", 0.5f },
        { "hostile-snake", 0.4f },
        { "hostile-slime", 0.4f },
        { "hostile-revenant", 0.9f },
        { "hostile-mimic", 0.5f },
        { "hostile-ratking", 0.5f },
        { "hostile-syndicate", 0.8f },
        { "hostile-generic", 0.5f },
    };

    private const float AvoidRange = 6f;

    private TimeSpan _nextBang;

    private void Perceive(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (now < comp.NextPerceive || comp.HiddenIn != null)
            return;

        comp.NextPerceive = now + TimeSpan.FromSeconds(0.8f);

        var coords = _transform.GetMapCoordinates(uid, xform);
        var allies = 0;
        EntityUid? fleeing = null;

        foreach (var (other, state) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, SightRange, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other == uid)
                continue;

            if (TryComp<ResidentComponent>(other, out var otherResident) && state.CurrentState == MobState.Alive)
            {
                allies++;
                if (otherResident.State == ResidentState.Flee)
                    fleeing = other;
            }

            Notice(uid, comp, other, state, now);
        }

        comp.Allies = allies;

        if (fleeing is { } runner
            && comp.State != ResidentState.Flee
            && comp.State != ResidentState.Fight
            && _random.Prob((1f - comp.Courage) * 0.35f)
            && _examine.InRangeUnOccluded(uid, runner, SightRange))
        {
            var threat = TryComp<ResidentComponent>(runner, out var runnerComp) && runnerComp.Target is { } target ? target : runner;
            Respond(uid, comp, "panic", threat, 0.7f, Stimulus.Noise);
        }
    }

    private string? HostileId(EntityUid other)
    {
        var proto = (MetaData(other).EntityPrototype?.ID ?? string.Empty).ToLowerInvariant();
        foreach (var (key, id) in ResidentCatalog.HostileKeywords)
        {
            if (proto.Contains(key))
                return id;
        }

        if (TryComp<NpcFactionMemberComponent>(other, out var member)
            && _faction.IsFactionHostile(OwnFaction, new Entity<NpcFactionMemberComponent?>(other, member)))
        {
            return "hostile-generic";
        }

        return null;
    }

    private string? AnimalId(EntityUid other)
    {
        var proto = (MetaData(other).EntityPrototype?.ID ?? string.Empty).ToLowerInvariant();
        foreach (var (key, id) in ResidentCatalog.AnimalKeywords)
        {
            if (proto.StartsWith(key))
                return id;
        }

        return null;
    }

    private string? ArmedId(EntityUid other)
    {
        foreach (var held in _hands.EnumerateHeld(other))
        {
            if (HasComp<GunComponent>(held))
                return "saw-armed-gun";

            if (ItemCategory(held) == "melee")
            {
                var proto = (MetaData(held).EntityPrototype?.ID ?? string.Empty).ToLowerInvariant();
                var blade = proto.Contains("sword") || proto.Contains("knife") || proto.Contains("dagger") || proto.Contains("katana") || proto.Contains("machete") || proto.Contains("spear") || proto.Contains("axe");
                return blade ? "saw-armed-blade" : "saw-armed-club";
            }
        }

        return null;
    }

    private string? JobEventId(EntityUid other)
    {
        if (!_idCard.TryFindIdCard(other, out var card) || card.Comp.JobPrototype is not { } job)
            return null;

        return ResidentCatalog.Jobs.GetValueOrDefault(job.Id);
    }

    private void Notice(EntityUid uid, ResidentComponent comp, EntityUid other, MobStateComponent state, TimeSpan now)
    {
        var id = string.Empty;
        var danger = 0f;
        var cooldown = 60f;
        var dead = state.CurrentState == MobState.Dead;
        var crit = state.CurrentState == MobState.Critical;
        var person = HasComp<HumanoidProfileComponent>(other);
        var stim = Stimulus.Seen;

        var hostile = dead ? null : HostileId(other);

        if (HasComp<ZombieComponent>(other) && !HasComp<SecurityCadetComponent>(uid))
        {
            if (dead)
            {
                id = "saw-zombie-corpse";
                cooldown = 120f;
            }
            else
            {
                var zombiePos = _transform.GetWorldPosition(other);
                var count = CountZombies(_transform.GetMapCoordinates(other), 9f, null);
                var distance = (zombiePos - _transform.GetWorldPosition(uid)).Length();
                id = !comp.ZombieEverSeen ? "zombie-first" : count >= 3 ? "zombie-horde" : distance < 4f ? "zombie-near" : "zombie-seen";
                danger = count >= 3 ? 0.95f : 0.75f;
                cooldown = 12f;
            }
        }
        else if (hostile != null && !person)
        {
            id = hostile;
            danger = HostileDanger.GetValueOrDefault(hostile, 0.5f);
            cooldown = 20f;
        }
        else if (person)
        {
            if (dead)
            {
                id = "saw-corpse";
                danger = 0.2f;
                cooldown = 120f;
            }
            else if (crit)
            {
                id = "saw-crit";
                danger = 0.1f;
                cooldown = 60f;
            }
            else if (TryComp<FlammableComponent>(other, out var flammable) && flammable.OnFire)
            {
                id = "saw-burning";
                danger = 0.2f;
                cooldown = 15f;
            }
            else
            {
                comp.Relations.TryGetValue(other, out var relation);
                var armed = ArmedId(other);

                if (relation != null && relation.Affinity <= -30f)
                {
                    id = "saw-enemy";
                    danger = 0.3f;
                }
                else if (HasGrudge(comp, other, now))
                {
                    id = "saw-enemy";
                    danger = 0.3f;
                }
                else if (armed != null)
                {
                    var distance = (_transform.GetWorldPosition(other) - _transform.GetWorldPosition(uid)).Length();
                    if (_combat.IsInCombatMode(other))
                    {
                        id = "saw-armed-threat";
                        danger = 0.8f;
                        cooldown = 6f;
                    }
                    else if (distance <= AvoidRange)
                    {
                        id = armed;
                        danger = 0.2f;
                        cooldown = 8f;
                        stim = Stimulus.Avoid;
                    }
                }
                else if (TryComp<CuffableComponent>(other, out var cuffable) && !cuffable.CanStillInteract)
                {
                    id = "saw-cuffed";
                    cooldown = 120f;
                }
                else if (HasComp<SleepingComponent>(other))
                {
                    id = "saw-sleeping";
                    cooldown = 120f;
                }
                else if (_standing.IsDown(other))
                {
                    id = "saw-down";
                    cooldown = 40f;
                }
                else if (HealthFraction(other) < 0.5f)
                {
                    id = "saw-wounded";
                    cooldown = 90f;
                }
                else if (relation != null && relation.Affinity >= 30f)
                {
                    id = "saw-friend";
                    cooldown = 120f;
                }
                else if (_random.Prob(0.08f))
                {
                    id = JobEventId(other) ?? string.Empty;
                    cooldown = 300f;
                }

                if (id == string.Empty)
                {
                    if (HasComp<ActorComponent>(other))
                    {
                        if (_random.Prob(0.2f * (0.5f + comp.Sociability)))
                            id = "saw-stranger";

                        cooldown = 150f;
                    }
                    else if (HasComp<ResidentComponent>(other))
                    {
                        if (_random.Prob(0.08f * (0.5f + comp.Sociability)))
                            id = "saw-resident";

                        cooldown = 100f;
                    }

                    if (id == string.Empty && _random.Prob(0.03f)
                        && TryComp<HumanoidProfileComponent>(other, out var profile)
                        && ResidentCatalog.Species.TryGetValue(profile.Species.Id, out var speciesId))
                    {
                        id = speciesId;
                        cooldown = 400f;
                    }
                }
            }
        }
        else if (!dead && _random.Prob(0.05f))
        {
            id = AnimalId(other) ?? string.Empty;
            cooldown = 120f;
        }

        if (id == string.Empty)
            return;

        if (!_examine.InRangeUnOccluded(uid, other, SightRange))
            return;

        if (!OffCooldown(comp, other, id, cooldown))
            return;

        if (person && !dead)
        {
            var relation = Relate(comp, other);
            relation.Meetings++;
            relation.LastSeen = now;
        }

        Respond(uid, comp, id, other, danger, stim);
    }

    private void OnSelfDamaged(EntityUid uid, ResidentComponent comp, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.DamageDelta == null || HasComp<ActorComponent>(uid))
            return;

        var total = args.DamageDelta.GetTotal().Float();
        if (total < 1f)
            return;

        var now = _timing.CurTime;
        comp.LastDamaged = now;

        if (TryComp<ResidentZombieComponent>(uid, out var zombieBrain))
        {
            zombieBrain.DodgeUntil = now + TimeSpan.FromSeconds(0.6f);
            zombieBrain.DodgeSide = _random.Prob(0.5f) ? 1 : -1;

            if (args.Origin is { } shooter && shooter != uid && _mobState.IsAlive(shooter) && !HasComp<ZombieComponent>(shooter))
                ZombieProvoke(comp, zombieBrain, shooter, now);

            return;
        }

        if (comp.HiddenIn != null)
            Emerge(uid, comp, now);

        var hp = HealthFraction(uid);
        var attacker = args.Origin;
        string id;
        var cooldown = 2.5f;
        var stim = Stimulus.Attacked;

        if (attacker is { } source && source != uid && Exists(source))
        {
            if (HasComp<ZombieComponent>(source) && !HasComp<SecurityCadetComponent>(uid))
                id = "zombie-bitten";
            else if (HasComp<ZombieComponent>(source))
                id = "attacked-person";
            else if (HostileId(source) != null && !HasComp<HumanoidProfileComponent>(source))
                id = "attacked-hostile";
            else if (HasComp<HumanoidProfileComponent>(source))
                id = "attacked-person";
            else
                id = "attacked-hostile";
        }
        else
        {
            attacker = null;
            cooldown = 12f;
            stim = Stimulus.Noise;

            var burn = 0f;
            var poison = 0f;
            var suffocate = 0f;
            var shock = 0f;
            foreach (var (type, amount) in args.DamageDelta.DamageDict)
            {
                var value = amount.Float();
                switch (type)
                {
                    case "Heat":
                    case "Cold":
                    case "Caustic":
                        burn += value;
                        break;
                    case "Poison":
                    case "Radiation":
                    case "Cellular":
                        poison += value;
                        break;
                    case "Asphyxiation":
                    case "Bloodloss":
                        suffocate += value;
                        break;
                    case "Shock":
                        shock += value;
                        break;
                }
            }

            if (hp < 0.2f)
                id = "hurt-critical";
            else if (suffocate > total * 0.5f)
                id = "hurt-suffocate";
            else if (shock > total * 0.5f)
                id = "hurt-shock";
            else if (poison > total * 0.5f)
                id = "hurt-poison";
            else if (burn > total * 0.5f)
                id = "hurt-burn";
            else if (hp < 0.55f || total >= 20f)
                id = "hurt-heavy";
            else
                id = "hurt-light";
        }

        if (!OffCooldown(comp, attacker ?? uid, id, cooldown))
            return;

        Respond(uid, comp, id, attacker, id == "zombie-bitten" ? 0.9f : id == "attacked-hostile" ? 0.6f : 0f, stim);
    }

    private void OnAnyDamaged(EntityUid uid, TransformComponent xform, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.DamageDelta == null || Count<ResidentComponent>() == 0)
            return;

        var total = args.DamageDelta.GetTotal().Float();
        var now = _timing.CurTime;

        if (args.Origin == null && total >= 40f && now >= _nextBang)
        {
            _nextBang = now + TimeSpan.FromSeconds(6);
            var map = _transform.GetMapCoordinates(uid);
            ZombieHear(map, 35f);
            foreach (var other in _lookup.GetEntitiesInRange<ResidentComponent>(map, 25f, LookupFlags.Dynamic | LookupFlags.Uncontained))
            {
                if (other.Owner == uid || !_mobState.IsAlive(other.Owner))
                    continue;

                Respond(other.Owner, other.Comp, "bang", uid, 0.4f, Stimulus.Noise);
            }

            return;
        }

        if (total < 3f || args.Origin is not { } attacker || attacker == uid || !HasComp<MobStateComponent>(uid))
            return;

        if (HasComp<MobStateComponent>(attacker))
        {
            _lastHit[attacker] = now;
            _lastVictim[attacker] = uid;
        }

        var victimMap = _transform.GetMapCoordinates(uid);
        foreach (var witness in _lookup.GetEntitiesInRange<ResidentComponent>(victimMap, SightRange + 1f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            var id = witness.Owner;
            if (id == uid || id == attacker || !_mobState.IsAlive(id))
                continue;

            if (!HasComp<HumanoidProfileComponent>(uid) && HasComp<SecurityCadetComponent>(id))
                continue;

            var friend = witness.Comp.Relations.TryGetValue(uid, out var relation) && relation.Affinity >= 30f;
            var eventId = friend ? "friend-attacked" : "saw-fight";
            var subject = friend ? uid : attacker;

            if (!OffCooldown(witness.Comp, subject, eventId, 6f) || !_examine.InRangeUnOccluded(id, uid, SightRange + 1f))
                continue;

            Respond(id, witness.Comp, eventId, attacker, friend ? 0.45f : 0.3f, friend ? Stimulus.FriendAttacked : Stimulus.Seen, friend ? NameOf(uid) : string.Empty);
        }
    }

    private void OnAnyMobState(EntityUid uid, TransformComponent xform, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || args.OldMobState == MobState.Dead || Count<ResidentComponent>() == 0)
            return;

        if (!HasComp<HumanoidProfileComponent>(uid))
            return;

        var map = _transform.GetMapCoordinates(uid);
        foreach (var witness in _lookup.GetEntitiesInRange<ResidentComponent>(map, SightRange + 1f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            var id = witness.Owner;
            if (id == uid || !_mobState.IsAlive(id) || !_examine.InRangeUnOccluded(id, uid, SightRange + 1f))
                continue;

            var friend = witness.Comp.Relations.TryGetValue(uid, out var relation) && relation.Affinity >= 30f;
            if (friend)
            {
                Respond(id, witness.Comp, "friend-killed", args.Origin, 0.6f, Stimulus.FriendKilled, NameOf(uid));
                continue;
            }

            if (args.Origin is { } killer && killer != id && HasComp<HumanoidProfileComponent>(killer))
                Respond(id, witness.Comp, "saw-kill", killer, 0.6f, Stimulus.Seen);
        }
    }

    private readonly HashSet<EntityUid> _seenProjectiles = new();

    private void PollGunfire()
    {
        if (Count<ResidentComponent>() == 0)
        {
            _seenProjectiles.Clear();
            return;
        }

        var current = new HashSet<EntityUid>();
        var query = EntityQueryEnumerator<ProjectileComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var projectile, out var xform))
        {
            current.Add(uid);
            if (!_seenProjectiles.Add(uid) || projectile.Shooter is not { } shooter)
                continue;

            OnGunNoise(shooter, _transform.GetMapCoordinates(uid, xform));
        }

        _seenProjectiles.IntersectWith(current);
    }

    private void OnGunNoise(EntityUid shooter, MapCoordinates map)
    {
        _lastShot[shooter] = _timing.CurTime;
        ZombieHear(map, 40f);
        foreach (var listener in _lookup.GetEntitiesInRange<ResidentComponent>(map, 28f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            var id = listener.Owner;
            if (id == shooter || !_mobState.IsAlive(id))
                continue;

            if (!OffCooldown(listener.Comp, shooter, "gunshot", 10f))
                continue;

            Respond(id, listener.Comp, "gunshot", shooter, 0.45f, Stimulus.Noise);
        }
    }
}

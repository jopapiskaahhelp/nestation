// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Cuffs.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Humanoid;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Strip.Components;
using Content.Shared.Zombies;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private static readonly ProtoId<ReagentPrototype> WaterId = "Water";

    private bool HasWater(EntityUid item)
    {
        if (!TryComp<SolutionManagerComponent>(item, out var manager))
            return false;

        foreach (var (_, solution) in _solution.EnumerateSolutions((item, manager)))
        {
            if (solution.Comp.Solution.GetTotalPrototypeQuantity(WaterId).Float() >= 20f)
                return true;
        }

        return false;
    }

    private bool HasCarriedWeapon(EntityUid uid)
    {
        foreach (var item in Carried(uid))
        {
            if (WeaponScore(item) >= 7f)
                return true;
        }

        return false;
    }

    private void SetActiveHandOf(EntityUid uid, EntityUid item)
    {
        if (!TryComp<HandsComponent>(uid, out var hands))
            return;

        foreach (var handId in hands.SortedHands)
        {
            if (_hands.TryGetHeldItem((uid, hands), handId, out var held) && held == item)
            {
                _hands.TrySetActiveHand((uid, hands), handId);
                return;
            }
        }
    }

    private void WieldBest(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (now < comp.NextWield)
            return;

        comp.NextWield = now + TimeSpan.FromSeconds(3);

        if (_melee.TryGetWeapon(uid, out var current, out _) && current != uid)
            return;

        EntityUid? best = null;
        var bestScore = 5f;
        foreach (var item in Carried(uid))
        {
            var score = WeaponScore(item);
            if (score <= bestScore)
                continue;

            bestScore = score;
            best = item;
        }

        if (best is not { } weapon || !TakeToHand(uid, weapon))
            return;

        SetActiveHandOf(uid, weapon);
    }

    private bool GearUp(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        comp.NextGear = now + TimeSpan.FromSeconds(_random.NextFloat(20f, 50f));

        var peaceful = comp.Traits.HasFlag(ResidentTrait.Peaceful);
        var fighter = comp.Traits.HasFlag(ResidentTrait.Aggressive) || comp.Traits.HasFlag(ResidentTrait.Paranoid);
        var prankster = comp.Traits.HasFlag(ResidentTrait.Joker) || comp.Traits.HasFlag(ResidentTrait.Aggressive) || comp.Traits.HasFlag(ResidentTrait.Greedy);

        if (!HasMeleeWeapon(uid) && !HasCarriedWeapon(uid) && (!peaceful || _random.Prob(0.4f)))
        {
            if (SearchForNeed(uid, comp, NeedKind.Weapon, now))
            {
                Say(uid, comp, "gear-weapon");
                return true;
            }
        }

        if (fighter && !HasCarried(uid, "cuffs", out _) && _random.Prob(0.5f) && SearchForNeed(uid, comp, NeedKind.Cuffs, now))
        {
            Say(uid, comp, "gear-cuffs");
            return true;
        }

        if (prankster && !HasCarried(uid, "peel", out _) && _random.Prob(0.45f) && SearchForNeed(uid, comp, NeedKind.Peel, now))
        {
            Say(uid, comp, "gear-peel");
            return true;
        }

        if (comp.Traits.HasFlag(ResidentTrait.Joker) && !HasCarried(uid, "waterbucket", out _) && _random.Prob(0.2f) && SearchForNeed(uid, comp, NeedKind.WaterBucket, now))
        {
            Say(uid, comp, "gear-bucket");
            return true;
        }

        return false;
    }

    private static Vector2 PredictAim(Vector2 origin, Vector2 targetPos, Vector2 velocity, float speed)
    {
        var aim = targetPos;
        for (var i = 0; i < 4; i++)
        {
            var time = (aim - origin).Length() / speed;
            aim = targetPos + velocity * time;
        }

        return aim;
    }

    private bool TryThrowSlippery(EntityUid uid, ResidentComponent comp, EntityUid target, TimeSpan now)
    {
        if (now < comp.NextThrow || _standing.IsDown(target))
            return false;

        var pos = _transform.GetWorldPosition(uid);
        var targetPos = _transform.GetWorldPosition(target);
        var distance = (targetPos - pos).Length();
        if (distance < 2.5f || distance > 9f)
            return false;

        var velocity = _physics.GetMapLinearVelocity(target);
        if (velocity.Length() < 0.8f || !_examine.InRangeUnOccluded(uid, target, 10f))
            return false;

        var bucket = false;
        EntityUid item;
        if (HasCarried(uid, "peel", out var peel))
        {
            item = peel;
        }
        else if (HasCarried(uid, "waterbucket", out var water))
        {
            item = water;
            bucket = true;
        }
        else
        {
            return false;
        }

        comp.NextThrow = now + TimeSpan.FromSeconds(3);
        var chance = comp.Traits.HasFlag(ResidentTrait.Joker) || comp.Traits.HasFlag(ResidentTrait.Aggressive) ? 0.9f : 0.55f;
        if (!_random.Prob(chance) || !TakeToHand(uid, item))
            return false;

        const float speed = 7f;
        var direction = PredictAim(pos, targetPos, velocity, speed) - pos;
        if (direction.LengthSquared() < 1f)
            return false;

        _hands.TryDrop(uid, item, checkActionBlocker: false);
        if (!_throwing.TryThrow(item, direction, speed, uid, 0f, recoil: false))
            return false;

        comp.NextThrow = now + TimeSpan.FromSeconds(8);
        comp.ThrownAt = target;
        comp.ThrownAtTime = now;
        Say(uid, comp, bucket ? "throw-water" : "throw-peel", force: true);
        return true;
    }

    private bool CanCuff(EntityUid uid, ResidentComponent comp, EntityUid target)
    {
        if (comp.NoCuff.Contains(target) || !TryComp<CuffableComponent>(target, out var cuffable) || cuffable.CuffedHandCount > 0)
            return false;

        return HasCarried(uid, "cuffs", out _);
    }

    private bool Incapacitated(EntityUid target)
    {
        return _standing.IsDown(target) || _mobState.IsCritical(target);
    }

    private void StartCuffing(EntityUid uid, ResidentComponent comp, EntityUid target)
    {
        comp.CuffTarget = target;
        comp.CuffStarted = TimeSpan.Zero;
        RemComp<NPCMeleeCombatComponent>(uid);
        StopMoving(uid);
        Say(uid, comp, "cuff-start", NameOf(target), force: true);
    }

    private void StopCuffing(EntityUid uid, ResidentComponent comp, EntityUid target, bool failed)
    {
        comp.CuffTarget = null;
        comp.CuffStarted = TimeSpan.Zero;

        if (!failed)
            return;

        comp.NoCuff.Add(target);
        Say(uid, comp, "cuff-fail", NameOf(target), force: true);
    }

    private bool ThinkCuffing(EntityUid uid, ResidentComponent comp, TransformComponent xform, EntityUid target, TimeSpan now)
    {
        if (TryComp<CuffableComponent>(target, out var cuffable) && cuffable.CuffedHandCount > 0)
        {
            comp.CuffTarget = null;
            comp.CuffStarted = TimeSpan.Zero;
            Say(uid, comp, "cuff-done", NameOf(target), force: true);
            return false;
        }

        var distance = (_transform.GetWorldPosition(target) - _transform.GetWorldPosition(xform)).Length();

        if (comp.CuffStarted == TimeSpan.Zero)
        {
            if (!Incapacitated(target))
            {
                StopCuffing(uid, comp, target, true);
                return false;
            }

            if (distance > 1.4f)
            {
                if (!HasComp<NPCSteeringComponent>(uid))
                    GoTo(uid, comp, Transform(target).Coordinates, 0.9f, false);

                return true;
            }

            StopMoving(uid);
            if (!HasCarried(uid, "cuffs", out var cuffs) || !TakeToHand(uid, cuffs) || !_cuffs.TryCuffing(uid, target, cuffs))
            {
                StopCuffing(uid, comp, target, true);
                return false;
            }

            comp.CuffStarted = now;
            return true;
        }

        if (now - comp.CuffStarted > TimeSpan.FromSeconds(7) || distance > 2.2f || !Incapacitated(target))
        {
            StopCuffing(uid, comp, target, true);
            return false;
        }

        return true;
    }

    private void FightTactics(EntityUid uid, ResidentComponent comp, TransformComponent xform, EntityUid target, TimeSpan now)
    {
        if (HasComp<ZombieComponent>(target) || !HasComp<HumanoidProfileComponent>(target))
            return;

        WieldBest(uid, comp, now);

        if (comp.ThrownAt == target && now - comp.ThrownAtTime < TimeSpan.FromSeconds(4) && _standing.IsDown(target))
        {
            comp.ThrownAt = null;
            Say(uid, comp, "slip-success", NameOf(target), force: true);
        }

        TryThrowSlippery(uid, comp, target, now);
    }

    private void OnPulled(EntityUid uid, ResidentComponent comp, PullStartedMessage args)
    {
        if (args.PulledUid != uid || HasComp<ActorComponent>(uid) || HasComp<ZombieComponent>(uid) || HasComp<CadetPrisonerComponent>(uid) || !_mobState.IsAlive(uid))
            return;

        var puller = args.PullerUid;
        var now = _timing.CurTime;
        comp.PulledBy = puller;
        comp.ResistAt = now + TimeSpan.FromSeconds(_random.NextFloat(1.5f, 3f));

        if (comp.TaskKind == ResidentTaskKind.Pry && comp.PryDoAfter != null)
        {
            comp.PryInterrupted = true;
            Say(uid, comp, "pry-pulled", NameOf(puller), force: true);
        }

        var friend = comp.Relations.TryGetValue(puller, out var relation) && relation.Affinity >= 30f;
        if (Incapacitated(uid))
        {
            Respond(uid, comp, "pulled-hurt", puller, 0f, Stimulus.Noise);
            return;
        }

        if (friend)
        {
            Respond(uid, comp, "pulled-friend", puller, 0f, Stimulus.Noise);
            return;
        }

        var rel = Relate(comp, puller);
        rel.Affinity = Math.Max(-100f, rel.Affinity - 10f);
        Respond(uid, comp, "pulled-start", puller, 0.25f, Stimulus.Attacked);
    }

    private void HandlePulled(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (comp.PulledBy == null)
            return;

        if (!TryComp<PullableComponent>(uid, out var pullable) || pullable.Puller == null)
        {
            comp.PulledBy = null;
            return;
        }

        if (now < comp.ResistAt || Incapacitated(uid))
            return;

        var puller = pullable.Puller.Value;
        var friend = comp.Relations.TryGetValue(puller, out var relation) && relation.Affinity >= 30f;
        comp.PulledBy = null;

        if (friend)
            return;

        _pulling.TryStopPull(uid, pullable, uid);
        Say(uid, comp, "pulled-resist", NameOf(puller), force: true);
    }

    private void OnStripFinished(Entity<TransformComponent> ent, ref StrippableDoAfterEvent ev)
    {
        if (ev.Cancelled || ev.InsertOrRemove || ev.Args.Target is not { } victim)
            return;

        var thief = ev.Args.User;
        if (thief == victim || !HasComp<HumanoidProfileComponent>(thief))
            return;

        var itemName = ev.Args.Used is { } used && Exists(used) ? ItemName(used) : string.Empty;
        var now = _timing.CurTime;

        if (TryComp<ResidentComponent>(victim, out var comp) && !HasComp<ActorComponent>(victim) && _mobState.IsAlive(victim) && !HasComp<ZombieComponent>(victim))
        {
            var rel = Relate(comp, thief);
            rel.Affinity = Math.Max(-100f, rel.Affinity - 30f);
            Respond(victim, comp, "stolen-item", thief, 0.2f, Stimulus.Attacked, string.Empty, itemName);
        }

        var coords = _transform.GetMapCoordinates(victim);
        foreach (var witness in _lookup.GetEntitiesInRange<ResidentComponent>(coords, 10f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            var id = witness.Owner;
            if (id == victim || id == thief || !_mobState.IsAlive(id) || HasComp<ZombieComponent>(id) || !_examine.InRangeUnOccluded(id, victim, 10f))
                continue;

            var rel = Relate(witness.Comp, thief);
            rel.Affinity = Math.Max(-100f, rel.Affinity - 10f);
            if (OffCooldown(witness.Comp, thief, "theft-seen", 20f))
                Respond(id, witness.Comp, "theft-seen", thief, 0.1f, Stimulus.Seen);
        }
    }
}

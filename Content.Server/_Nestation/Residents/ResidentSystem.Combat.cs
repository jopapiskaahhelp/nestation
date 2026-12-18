// Nestation New City CC BY-NC 3.0
using Robust.Shared.Random;
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.Item;
using Content.Shared.Weapons.Melee;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private void StartFlee(EntityUid uid, ResidentComponent comp, EntityUid? from, TimeSpan now, bool run = true)
    {
        if (from != null && HasComp<SecurityCadetComponent>(uid))
            return;

        RemComp<NPCMeleeCombatComponent>(uid);
        StopMoving(uid);
        ReleasePose(uid, comp);

        comp.State = ResidentState.Flee;
        comp.Target = from;
        comp.Walking = !run;
        comp.Goal = null;
        comp.TaskKind = ResidentTaskKind.None;
        comp.TaskTarget = null;
        comp.FleeUntil = now + TimeSpan.FromSeconds(run ? _random.NextFloat(8f, 14f) : _random.NextFloat(3f, 6f));

        PickFleeGoal(uid, comp, now);
    }

    private void PickFleeGoal(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        comp.NextFleeRepath = now + TimeSpan.FromSeconds(1.5f);

        var map = _transform.GetMapCoordinates(uid);
        Vector2 away;

        if (comp.Target is { } threat && Exists(threat))
        {
            var delta = map.Position - _transform.GetWorldPosition(threat);
            away = delta.LengthSquared() < 0.01f ? _random.NextAngle().ToVec() : Vector2.Normalize(delta);
        }
        else
        {
            away = _random.NextAngle().ToVec();
        }

        EntityCoordinates? best = null;
        var bestScore = float.MinValue;

        for (var i = 0; i < 14; i++)
        {
            var dir = Angle.FromDegrees(i * (360.0 / 14.0)).RotateVec(away);
            var distance = _random.NextFloat(8f, 15f);
            var pos = map.Position + dir * distance;

            if (!TryResolveFloor(map.MapId, pos, out var coords))
                continue;

            var score = Vector2.Dot(dir, away) * 10f + distance * 0.2f + _random.NextFloat(0f, 2f);
            if (score <= bestScore)
                continue;

            bestScore = score;
            best = coords;
        }

        if (best is not { } goal)
        {
            comp.Goal = null;
            return;
        }

        comp.Goal = goal;
        GoTo(uid, comp, goal, 1.5f, comp.Walking);
    }

    private void ThinkFlee(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        var threatNear = false;
        if (comp.Target is { } threat && Exists(threat) && _mobState.IsAlive(threat))
        {
            var dist = (_transform.GetWorldPosition(threat) - _transform.GetWorldPosition(xform)).Length();
            threatNear = dist < (comp.Walking ? 7f : 9f);
        }

        if (now >= comp.FleeUntil)
        {
            if (!threatNear)
            {
                StopMoving(uid);
                comp.State = ResidentState.Idle;
                comp.Target = null;
                comp.Walking = true;
                comp.PauseUntil = now + TimeSpan.FromSeconds(_random.NextFloat(1.5f, 3f));
                Say(uid, comp, "relief", force: true);
                return;
            }

            comp.FleeUntil = now + TimeSpan.FromSeconds(4);
        }

        if (now < comp.NextFleeRepath)
            return;

        if (!TryComp<NPCSteeringComponent>(uid, out var steering) || steering.Status != SteeringStatus.Moving)
            PickFleeGoal(uid, comp, now);
        else
            comp.NextFleeRepath = now + TimeSpan.FromSeconds(1f);
    }

    private void StartFight(EntityUid uid, ResidentComponent comp, EntityUid target, TimeSpan now)
    {
        if (!Exists(target) || !_mobState.IsAlive(target))
            return;

        if (now < comp.CalmUntil)
            return;

        if (TryComp<SecurityCadetComponent>(uid, out var cadetFight))
        {
            if (cadetFight.Mode == CadetMode.None)
                BeginIncident(uid, comp, cadetFight, target, CadetIncident.Fight, now);

            return;
        }

        if (comp.State == ResidentState.Fight && comp.Target == target)
            return;

        StopMoving(uid);
        ReleasePose(uid, comp);

        comp.State = ResidentState.Fight;
        comp.Target = target;
        comp.Walking = false;
        comp.Goal = null;
        comp.TaskKind = ResidentTaskKind.None;
        comp.TaskTarget = null;
        comp.FightUntil = now + TimeSpan.FromSeconds(25);

        comp.CuffTarget = null;
        TryGrabWeapon(uid, comp);
        WieldBest(uid, comp, now);

        if (_random.Prob(0.6f))
            Say(uid, comp, "fight-start", NameOf(target), force: true);

        var melee = EnsureComp<NPCMeleeCombatComponent>(uid);
        melee.Target = target;
        melee.MissChance = 0.25f;
    }

    private void ThinkFight(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (comp.Target is not { } target || !Exists(target) || !_mobState.IsAlive(target) || _mobState.IsCritical(target))
        {
            EndFight(uid, comp, now, true);
            return;
        }

        var dist = (_transform.GetWorldPosition(target) - _transform.GetWorldPosition(xform)).Length();
        if (dist > 18f)
        {
            EndFight(uid, comp, now, false);
            return;
        }

        FightTactics(uid, comp, xform, target, now);

        if (comp.CuffTarget == target)
        {
            if (ThinkCuffing(uid, comp, xform, target, now))
                return;
        }
        else if (_standing.IsDown(target) && CanCuff(uid, comp, target) && !HasComp<ZombieComponent>(target) && dist < 9f)
        {
            StartCuffing(uid, comp, target);
            return;
        }

        if (HealthFraction(uid) < 0.3f && comp.Courage < 0.85f)
        {
            Say(uid, comp, "fight-low", force: true);
            StartFlee(uid, comp, target, now);
            return;
        }

        if (now - comp.LastDamaged < TimeSpan.FromSeconds(4))
            comp.FightUntil = now + TimeSpan.FromSeconds(15);

        if (now >= comp.FightUntil)
        {
            EndFight(uid, comp, now, false);
            return;
        }

        if (!TryComp<NPCMeleeCombatComponent>(uid, out var melee))
        {
            melee = EnsureComp<NPCMeleeCombatComponent>(uid);
            melee.MissChance = 0.25f;
        }

        melee.Target = target;
    }

    private void EndFight(EntityUid uid, ResidentComponent comp, TimeSpan now, bool won)
    {
        comp.CuffTarget = null;
        comp.ThrownAt = null;
        var killedZombie = won && comp.Target is { } fought && Exists(fought) && HasComp<ZombieComponent>(fought);
        RemComp<NPCMeleeCombatComponent>(uid);
        StopMoving(uid);

        comp.State = ResidentState.Idle;
        comp.Target = null;
        comp.Walking = true;
        comp.PauseUntil = now + TimeSpan.FromSeconds(_random.NextFloat(2f, 4f));

        if (killedZombie)
            Say(uid, comp, "zombie-kill", force: true);
        else if (won && _random.Prob(0.7f))
            Say(uid, comp, "fight-win", force: true);
        else if (_random.Prob(0.5f))
            Say(uid, comp, "relief", force: true);
    }

    private void TryGrabWeapon(EntityUid uid, ResidentComponent comp)
    {
        if (HasMeleeWeapon(uid))
            return;

        var coords = _transform.GetMapCoordinates(uid);
        EntityUid? best = null;
        var bestDamage = 7f;
        var bestDist = 4f;

        foreach (var (item, weapon) in _lookup.GetEntitiesInRange<MeleeWeaponComponent>(coords, 4f, LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Uncontained))
        {
            if (!HasComp<ItemComponent>(item) || _container.IsEntityInContainer(item) || weapon.Damage == null)
                continue;

            var damage = weapon.Damage.GetTotal().Float();
            var dist = (_transform.GetWorldPosition(item) - coords.Position).Length();
            if (damage < bestDamage || dist > bestDist)
                continue;

            bestDamage = damage;
            bestDist = dist;
            best = item;
        }

        if (best is not { } found)
            return;

        if (_hands.TryPickupAnyHand(uid, found, checkActionBlocker: false))
            Say(uid, comp, "weapon-grab", item: ItemName(found), force: true);
    }
}

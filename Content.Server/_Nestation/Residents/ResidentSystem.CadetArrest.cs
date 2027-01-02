// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Shared.Cuffs.Components;
using Content.Shared.Humanoid;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private bool CadetResisting(EntityUid uid, SecurityCadetComponent cadet, EntityUid target)
    {
        if (!_lastHit.TryGetValue(target, out var hit) || hit < cadet.ArrestStarted)
            return false;

        if (_lastVictim.TryGetValue(target, out var victim) && victim == uid)
            return true;

        return cadet.Contact && HasComp<ActorComponent>(target);
    }

    private void CadetStartFire(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityUid target, TimeSpan now)
    {
        cadet.Mode = CadetMode.Fire;
        cadet.ModeStarted = now;
        cadet.LostSince = TimeSpan.Zero;
        cadet.EndAfterReload = !HasComp<ZombieComponent>(target);
        comp.Walking = false;
        DrawSidearm(uid, cadet);
    }

    private bool CadetCloseIn(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, EntityUid target, TimeSpan now)
    {
        var tx = Transform(target);
        var dist = (_transform.GetWorldPosition(tx) - _transform.GetWorldPosition(xform)).Length();
        var player = HasComp<ActorComponent>(target);
        var armed = HoldsWeapon(target) || cadet.Incident == CadetIncident.Explosive;

        if (dist <= 2f)
        {
            cadet.Contact = true;
            cadet.EscapeSince = TimeSpan.Zero;
        }

        if (cadet.Contact)
        {
            if (dist > 7f)
            {
                StartPursuit(uid, comp, cadet, target, armed, now);
                return true;
            }

            if (dist > 4.5f)
            {
                if (cadet.EscapeSince == TimeSpan.Zero)
                {
                    cadet.EscapeSince = now;
                }
                else if (now - cadet.EscapeSince >= TimeSpan.FromSeconds(1.2f))
                {
                    StartPursuit(uid, comp, cadet, target, armed, now);
                    return true;
                }
            }
            else
            {
                cadet.EscapeSince = TimeSpan.Zero;
            }
        }
        else if (player && now - cadet.ModeStarted > TimeSpan.FromSeconds(7))
        {
            StartPursuit(uid, comp, cadet, target, armed, now);
            return true;
        }

        if (dist <= CadetCuffRange)
            return false;

        if (now >= cadet.NextRepath)
        {
            cadet.NextRepath = now + TimeSpan.FromSeconds(0.4f);
            GoTo(uid, comp, tx.Coordinates, 1f, false);
        }

        return true;
    }

    private void ThinkCadetWarn(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;
        StopMoving(uid);
        FaceToward(uid, target);

        if (!cadet.ObeyRolled && now >= cadet.ObeyAt)
        {
            cadet.ObeyRolled = true;

            if (!HasComp<ActorComponent>(target)
                && !HasComp<ZombieComponent>(target)
                && TryComp<ResidentComponent>(target, out var targetComp)
                && _random.Prob(0.5f))
            {
                CadetCalm(target, targetComp, now);
                CadetEnd(uid, comp, cadet, now);
                return;
            }
        }

        if (now < cadet.ModeDeadline)
            return;

        if (!CadetAggressive(target, cadet.WarnAt))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        cadet.Mode = CadetMode.Approach;
        cadet.ModeStarted = now;
        cadet.ModeDeadline = now + TimeSpan.FromSeconds(30);
        cadet.ArrestStarted = now;
        cadet.Contact = false;
        comp.Walking = false;
        Say(uid, comp, "cadet-arrest", NameOf(target), force: true);
    }

    private void ThinkCadetApproach(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;

        if (CadetResisting(uid, cadet, target))
        {
            CadetStartFire(uid, comp, cadet, target, now);
            return;
        }

        if (now > cadet.ModeDeadline && !cadet.Contact)
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        if (CadetCloseIn(uid, comp, cadet, xform, target, now))
            return;

        StopMoving(uid);
        FaceToward(uid, target);

        if (HasComp<ActorComponent>(target))
        {
            if (HoldsWeapon(target))
            {
                cadet.Mode = CadetMode.Disarm;
                cadet.ModeStarted = now;
                cadet.ModeDeadline = now + TimeSpan.FromSeconds(5);
                cadet.WarnAt = now;
                Say(uid, comp, "cadet-drop-weapon", NameOf(target), force: true);
                return;
            }

            cadet.Mode = CadetMode.Cuff;
            cadet.ModeStarted = now;
            cadet.CuffStarted = TimeSpan.Zero;
            return;
        }

        var zombie = HasComp<ZombieComponent>(target);

        if (!cadet.ResistRolled)
        {
            cadet.ResistRolled = true;
            cadet.Resists = zombie || _random.Prob(0.5f);
        }

        if (cadet.Resists)
        {
            if (TryComp<ResidentComponent>(target, out var resisting) && !zombie)
                Say(target, resisting, "cadet-resist", force: true);

            CadetStartFire(uid, comp, cadet, target, now);
            return;
        }

        if (TryComp<ResidentComponent>(target, out var surrendering))
            CadetSurrender(uid, target, surrendering, now);

        cadet.Mode = CadetMode.Cuff;
        cadet.ModeStarted = now;
        cadet.CuffStarted = TimeSpan.Zero;
    }

    private void CadetSurrender(EntityUid uid, EntityUid target, ResidentComponent targetComp, TimeSpan now)
    {
        if (targetComp.State == ResidentState.Fight)
            EndFight(target, targetComp, now, false);

        StopMoving(target);

        foreach (var held in _hands.EnumerateHeld(target).ToArray())
        {
            if (HasComp<GunComponent>(held) || ItemCategory(held) == "melee")
                _hands.TryDrop(target, held, checkActionBlocker: false);
        }

        var prisoner = EnsureComp<CadetPrisonerComponent>(target);
        prisoner.Arrester = uid;
        prisoner.Handler = uid;
        prisoner.Phase = PrisonerPhase.Transit;
        prisoner.Cuffed = false;
        prisoner.Since = now;
        prisoner.OrphanSince = TimeSpan.Zero;

        Say(target, targetComp, "cadet-surrender", force: true);
    }

    private void ThinkCadetDisarm(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;
        FaceToward(uid, target);

        if (CadetResisting(uid, cadet, target))
        {
            CadetStartFire(uid, comp, cadet, target, now);
            return;
        }

        if (CadetFired(target, cadet.WarnAt) || CadetAggressive(target, cadet.WarnAt))
        {
            StartPursuit(uid, comp, cadet, target, true, now);
            return;
        }

        if (!HoldsWeapon(target))
        {
            cadet.Mode = CadetMode.Cuff;
            cadet.ModeStarted = now;
            cadet.CuffStarted = TimeSpan.Zero;
            return;
        }

        if (CadetCloseIn(uid, comp, cadet, xform, target, now))
            return;

        StopMoving(uid);

        if (now >= cadet.ModeDeadline)
            StartPursuit(uid, comp, cadet, target, true, now);
    }

    private EntityUid? CadetTakeCuffs(EntityUid uid)
    {
        foreach (var held in _hands.EnumerateHeld(uid))
        {
            if (HasComp<HandcuffComponent>(held))
                return held;
        }

        if (_inventory.TryGetSlotEntity(uid, "belt", out var belt)
            && TakeFromStorageItem(uid, belt.Value, item => HasComp<HandcuffComponent>(item)))
        {
            foreach (var held in _hands.EnumerateHeld(uid))
            {
                if (HasComp<HandcuffComponent>(held))
                    return held;
            }
        }

        if (HasCarried(uid, "cuffs", out var carried) && TakeToHand(uid, carried))
            return carried;

        return null;
    }

    private void ThinkCadetCuff(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;
        var player = HasComp<ActorComponent>(target);

        if (CadetResisting(uid, cadet, target))
        {
            CadetStartFire(uid, comp, cadet, target, now);
            return;
        }

        if (IsCuffed(target))
        {
            CadetFinishCuff(uid, comp, cadet, target, now);
            return;
        }

        if (CadetCloseIn(uid, comp, cadet, xform, target, now))
        {
            // Moving away breaks the cuffing, so start over as soon as the target is in reach again.
            cadet.CuffStarted = TimeSpan.Zero;
            return;
        }

        StopMoving(uid);
        FaceToward(uid, target);

        if (cadet.CuffStarted == TimeSpan.Zero)
        {
            var cuffs = CadetTakeCuffs(uid);
            if (cuffs == null || !_cuffs.TryCuffing(uid, target, cuffs.Value))
            {
                cadet.CuffTries++;
                if (cadet.CuffTries >= 3)
                    CadetEnd(uid, comp, cadet, now);

                return;
            }

            cadet.CuffStarted = now;
            return;
        }

        if (now - cadet.CuffStarted <= TimeSpan.FromSeconds(8))
            return;

        cadet.CuffStarted = TimeSpan.Zero;
        cadet.CuffTries++;

        if (cadet.CuffTries < 3)
            return;

        if (player)
            StartPursuit(uid, comp, cadet, target, false, now);
        else
            CadetEnd(uid, comp, cadet, now);
    }

    private void CadetFinishCuff(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityUid target, TimeSpan now)
    {
        var prisoner = EnsureComp<CadetPrisonerComponent>(target);
        prisoner.Arrester = uid;
        prisoner.Handler = uid;
        prisoner.Phase = PrisonerPhase.Transit;
        prisoner.Cuffed = true;
        prisoner.Since = now;
        prisoner.OrphanSince = TimeSpan.Zero;

        _wanted.Remove(target);

        cadet.Mode = CadetMode.Escort;
        cadet.ModeStarted = now;
        cadet.ModeDeadline = now + TimeSpan.FromSeconds(150);
        cadet.CuffStarted = TimeSpan.Zero;
        comp.Walking = true;

        Say(uid, comp, "cadet-cuffed", NameOf(target), force: true);
    }

    private void ThinkCadetFire(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;
        var zombie = HasComp<ZombieComponent>(target);

        if (cadet.Incident == CadetIncident.Explosive && !HoldsExplosive(target))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        if (cadet.Incident is not (CadetIncident.Hostile or CadetIncident.Kill) && !zombie && _mobState.IsCritical(target))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var dist = (_transform.GetWorldPosition(target) - _transform.GetWorldPosition(xform)).Length();
        var visible = dist <= 12f && _examine.InRangeUnOccluded(uid, target, 12f);

        if (!visible || dist > 10f)
        {
            if (zombie)
            {
                StopMoving(uid);
                FaceToward(uid, target);

                if (now - cadet.ModeStarted > TimeSpan.FromSeconds(40))
                    CadetEnd(uid, comp, cadet, now);

                return;
            }

            if (cadet.LostSince == TimeSpan.Zero)
                cadet.LostSince = now;
            else if (now - cadet.LostSince > TimeSpan.FromSeconds(8))
            {
                CadetEnd(uid, comp, cadet, now);
                return;
            }

            if (now >= cadet.NextRepath)
            {
                cadet.NextRepath = now + TimeSpan.FromSeconds(0.5f);
                GoTo(uid, comp, Transform(target).Coordinates, 6f, false);
            }

            return;
        }

        cadet.LostSince = TimeSpan.Zero;
        StopMoving(uid);
        FaceToward(uid, target);
        CadetShoot(uid, cadet, xform, target, zombie && _random.Prob(0.7f), now);
    }
}

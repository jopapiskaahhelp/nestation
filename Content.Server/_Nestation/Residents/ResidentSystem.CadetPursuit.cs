// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Shared.Buckle.Components;
using Content.Shared.Cuffs.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Storage;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private void StartPursuit(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityUid target, bool fire, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(target);

        cadet.Mode = CadetMode.Pursuit;
        cadet.Offender = target;
        cadet.PursuitStarted = now;
        cadet.LastSeen = now;
        cadet.LostSince = TimeSpan.Zero;
        cadet.StillSince = TimeSpan.Zero;
        cadet.LastKnown = pos;
        cadet.SamplePos = pos;
        cadet.SampleAt = now;
        cadet.NextShout = now;
        cadet.NextRepath = TimeSpan.Zero;
        cadet.EndAfterReload = false;

        if (fire)
        {
            cadet.PursuitFireAt = now;
            cadet.PursuitGiveUp = now + TimeSpan.FromSeconds(60);
        }
        else if (_random.Prob(0.5f))
        {
            cadet.PursuitFireAt = now + TimeSpan.FromSeconds(4);
            cadet.PursuitGiveUp = now + TimeSpan.FromSeconds(45);
        }
        else
        {
            cadet.PursuitFireAt = TimeSpan.MaxValue;
            cadet.PursuitGiveUp = now + TimeSpan.FromSeconds(10);
        }

        comp.State = ResidentState.Fight;
        comp.Target = target;
        comp.Walking = false;
        comp.Goal = null;

        DrawSidearm(uid, cadet);
        Say(uid, comp, "cadet-chase", NameOf(target), force: true);
        cadet.NextShout = now + TimeSpan.FromSeconds(2.5f);
    }

    private void CadetGiveUp(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityUid target, TimeSpan now)
    {
        CadetRemember(target, now);
        Say(uid, comp, "cadet-lost", NameOf(target), force: true);
        CadetEnd(uid, comp, cadet, now);
    }

    private void ThinkCadetPursuit(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;
        var tx = Transform(target);
        var tpos = _transform.GetWorldPosition(tx);
        var self = _transform.GetWorldPosition(xform);
        var dist = (tpos - self).Length();
        var visible = tx.MapID == xform.MapID && dist <= 14f && _examine.InRangeUnOccluded(uid, target, 14f);
        var firing = now >= cadet.PursuitFireAt;

        if (now >= cadet.PursuitGiveUp)
        {
            CadetGiveUp(uid, comp, cadet, target, now);
            return;
        }

        if (visible)
        {
            cadet.LastKnown = tpos;
            cadet.LastSeen = now;
            cadet.LostSince = TimeSpan.Zero;

            var speed = 3f;
            if (cadet.SamplePos is { } last && now > cadet.SampleAt)
                speed = (tpos - last).Length() / (float) (now - cadet.SampleAt).TotalSeconds;

            cadet.SamplePos = tpos;
            cadet.SampleAt = now;

            if (!firing && speed < 0.8f && dist <= 9f)
            {
                if (cadet.StillSince == TimeSpan.Zero)
                {
                    cadet.StillSince = now;
                }
                else if (now - cadet.StillSince >= TimeSpan.FromSeconds(1.5f))
                {
                    cadet.Mode = CadetMode.Approach;
                    cadet.ModeStarted = now;
                    cadet.ModeDeadline = now + TimeSpan.FromSeconds(30);
                    cadet.ArrestStarted = now;
                    cadet.Contact = false;
                    cadet.StillSince = TimeSpan.Zero;
                    Say(uid, comp, "cadet-arrest", NameOf(target), force: true);
                    return;
                }
            }
            else
            {
                cadet.StillSince = TimeSpan.Zero;
            }

            if (now >= cadet.NextShout)
            {
                cadet.NextShout = now + TimeSpan.FromSeconds(2.5f);
                Say(uid, comp, "cadet-chase", NameOf(target), force: true);
            }

            if (firing && dist <= 11f)
                CadetShoot(uid, cadet, xform, target, false, now);

            if (now >= cadet.NextRepath)
            {
                cadet.NextRepath = now + TimeSpan.FromSeconds(0.4f);
                GoTo(uid, comp, tx.Coordinates, firing ? 5f : 1.2f, false);
            }

            return;
        }

        if (cadet.LostSince == TimeSpan.Zero)
            cadet.LostSince = now;

        if (now - cadet.LostSince > TimeSpan.FromSeconds(6))
        {
            CadetGiveUp(uid, comp, cadet, target, now);
            return;
        }

        if (cadet.LastKnown is { } known && now >= cadet.NextRepath)
        {
            cadet.NextRepath = now + TimeSpan.FromSeconds(0.5f);
            if (TryResolveNear(xform.MapID, known, out var coords))
                GoTo(uid, comp, coords, 1f, false);
        }
    }

    private bool TryFindBrigZone(EntityUid from, CadetBrigZoneKind kind, out EntityUid zone, out CadetBrigZoneComponent zoneComp)
    {
        zone = default;
        zoneComp = default!;

        var map = Transform(from).MapID;
        var pos = _transform.GetWorldPosition(from);
        var best = float.MaxValue;
        var found = false;

        var query = EntityQueryEnumerator<CadetBrigZoneComponent, TransformComponent>();
        while (query.MoveNext(out var id, out var candidate, out var zx))
        {
            if (candidate.Kind != kind || zx.MapID != map)
                continue;

            var distance = (_transform.GetWorldPosition(zx) - pos).LengthSquared();
            if (distance >= best)
                continue;

            best = distance;
            zone = id;
            zoneComp = candidate;
            found = true;
        }

        return found;
    }

    private EntityUid? FindBrigChair(MapCoordinates origin, float radius, HashSet<EntityUid> bad)
    {
        EntityUid? best = null;
        var bestDistance = float.MaxValue;

        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(origin, radius, LookupFlags.Static | LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (!strap.Comp.Enabled || strap.Comp.BuckledEntities.Count > 0 || bad.Contains(strap.Owner))
                continue;

            var distance = (_transform.GetWorldPosition(strap.Owner) - origin.Position).LengthSquared();
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            best = strap.Owner;
        }

        return best;
    }

    private bool CadetEnsurePull(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityUid target, TransformComponent xform, TimeSpan now)
    {
        if (_pulling.GetPulling(uid) == target)
            return true;

        var dist = (_transform.GetWorldPosition(target) - _transform.GetWorldPosition(xform)).Length();
        if (dist > 1.6f)
        {
            if (now >= cadet.NextRepath)
            {
                cadet.NextRepath = now + TimeSpan.FromSeconds(0.4f);
                GoTo(uid, comp, Transform(target).Coordinates, 0.9f, false);
            }

            return false;
        }

        StopMoving(uid);
        _combat.SetInCombatMode(uid, false);

        if (_pulling.TryStartPull(uid, target))
            return true;

        HolsterSidearm(uid, cadet);
        return _pulling.TryStartPull(uid, target);
    }

    private void ThinkCadetEscort(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender) || !TryComp<CadetPrisonerComponent>(cadet.Offender, out var prisoner))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;
        prisoner.Handler = uid;

        if (!IsCuffed(target))
        {
            RemComp<CadetPrisonerComponent>(target);

            if (HasComp<ActorComponent>(target))
            {
                CadetRemember(target, now);
                StartPursuit(uid, comp, cadet, target, false, now);
                return;
            }

            CadetEnd(uid, comp, cadet, now);
            return;
        }

        if (!CadetEnsurePull(uid, comp, cadet, target, xform, now))
            return;

        var self = _transform.GetWorldPosition(xform);
        var tpos = _transform.GetWorldPosition(target);

        if (!TryFindBrigZone(uid, CadetBrigZoneKind.Seat, out var zone, out _))
        {
            cadet.Mode = CadetMode.Seat;
            cadet.SeatStarted = now;
            return;
        }

        var zoneXform = Transform(zone);
        var zpos = _transform.GetWorldPosition(zoneXform);

        if ((zpos - tpos).Length() <= 2f || (zpos - self).Length() <= 2f || now > cadet.ModeDeadline)
        {
            cadet.Mode = CadetMode.Seat;
            cadet.SeatStarted = now;
            return;
        }

        if (now >= cadet.NextRepath)
        {
            cadet.NextRepath = now + TimeSpan.FromSeconds(0.6f);
            GoTo(uid, comp, zoneXform.Coordinates, 1.2f, true);
        }
    }

    private void ThinkCadetSeat(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender) || !TryComp<CadetPrisonerComponent>(cadet.Offender, out var prisoner))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;

        if (!IsCuffed(target))
        {
            cadet.Mode = CadetMode.Escort;
            return;
        }

        if (cadet.SeatStarted == TimeSpan.Zero)
            cadet.SeatStarted = now;

        MapCoordinates origin;
        float radius;

        if (TryFindBrigZone(uid, CadetBrigZoneKind.Seat, out var zone, out var zoneComp))
        {
            origin = _transform.GetMapCoordinates(zone);
            radius = Math.Max(zoneComp.Radius, 3f);
        }
        else
        {
            origin = _transform.GetMapCoordinates(uid, xform);
            radius = 10f;
        }

        if (cadet.SeatChair is not { } chair || !Exists(chair) || (TryComp<StrapComponent>(chair, out var strapState) && strapState.BuckledEntities.Count > 0))
        {
            cadet.SeatChair = FindBrigChair(origin, radius, cadet.SeatBad);

            if (cadet.SeatChair == null)
            {
                CadetJail(uid, comp, cadet, target, prisoner, null, now);
                return;
            }

            chair = cadet.SeatChair.Value;
            cadet.SeatStarted = now;
        }

        var chairXform = Transform(chair);
        var chairDistance = (_transform.GetWorldPosition(chairXform) - _transform.GetWorldPosition(target)).Length();

        if (chairDistance > 1.2f && now - cadet.SeatStarted <= TimeSpan.FromSeconds(7))
        {
            if (_pulling.GetPulling(uid) != target)
                CadetEnsurePull(uid, comp, cadet, target, xform, now);

            if (now >= cadet.NextRepath)
            {
                cadet.NextRepath = now + TimeSpan.FromSeconds(0.5f);
                GoTo(uid, comp, chairXform.Coordinates, 0.8f, true);
            }

            return;
        }

        StopMoving(uid);
        CadetStopPull(uid);
        _transform.SetCoordinates(target, chairXform.Coordinates);

        if (_buckle.TryBuckle(target, uid, chair, popup: false))
        {
            CadetJail(uid, comp, cadet, target, prisoner, chair, now);
            return;
        }

        cadet.SeatBad.Add(chair);
        cadet.SeatChair = null;
        cadet.SeatFails++;
        cadet.SeatStarted = now;

        if (cadet.SeatFails >= 3)
            CadetJail(uid, comp, cadet, target, prisoner, null, now);
    }

    private void CadetJail(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityUid target, CadetPrisonerComponent prisoner, EntityUid? chair, TimeSpan now)
    {
        prisoner.Phase = PrisonerPhase.Seated;
        prisoner.Cuffed = true;
        prisoner.Chair = chair;
        prisoner.Arrester = uid;
        prisoner.Handler = null;
        prisoner.OrphanSince = TimeSpan.Zero;
        prisoner.ReleaseAt = now + CadetJailTime;

        Say(uid, comp, "cadet-seated", NameOf(target), force: true);
        CadetEnd(uid, comp, cadet, now);
    }

    private void ThinkCadetRelease(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (!CadetValid(cadet.Offender) || !TryComp<CadetPrisonerComponent>(cadet.Offender, out var prisoner))
        {
            CadetEnd(uid, comp, cadet, now);
            return;
        }

        var target = cadet.Offender!.Value;
        prisoner.Handler = uid;

        if (now > cadet.ModeDeadline || !IsCuffed(target))
        {
            CadetFreePrisoner(uid, comp, cadet, target, prisoner, now);
            return;
        }

        var tx = Transform(target);
        var self = _transform.GetWorldPosition(xform);
        var dist = (_transform.GetWorldPosition(tx) - self).Length();

        if (cadet.ReleasePhase == 0)
        {
            if (dist > 1.5f)
            {
                if (now >= cadet.NextRepath)
                {
                    cadet.NextRepath = now + TimeSpan.FromSeconds(0.5f);
                    GoTo(uid, comp, tx.Coordinates, 1f, false);
                }

                return;
            }

            StopMoving(uid);
            FaceToward(uid, target);

            if (TryComp<BuckleComponent>(target, out var buckle) && buckle.Buckled)
                _buckle.TryUnbuckle(new Entity<BuckleComponent?>(target, buckle), uid, false);

            prisoner.Chair = null;
            prisoner.Phase = PrisonerPhase.Transit;
            cadet.ReleaseFrom ??= self;
            cadet.ReleasePhase = 1;
            Say(uid, comp, "cadet-release-start", NameOf(target), force: true);
            return;
        }

        if (!CadetEnsurePull(uid, comp, cadet, target, xform, now))
            return;

        Vector2 exitPos;
        EntityCoordinates exitCoords;

        if (TryFindBrigZone(uid, CadetBrigZoneKind.Exit, out var exit, out _))
        {
            var exitXform = Transform(exit);
            exitPos = _transform.GetWorldPosition(exitXform);
            exitCoords = exitXform.Coordinates;
        }
        else
        {
            if (!TryFindBrigZone(uid, CadetBrigZoneKind.Seat, out var seat, out _))
            {
                CadetFreePrisoner(uid, comp, cadet, target, prisoner, now);
                return;
            }

            var seatPos = _transform.GetWorldPosition(Transform(seat));
            var from = cadet.ReleaseFrom ?? self;
            var away = from - seatPos;
            away = away.LengthSquared() < 1f ? new Vector2(1f, 0f) : Vector2.Normalize(away);
            exitPos = seatPos + away * 7f;

            if (!TryResolveNear(xform.MapID, exitPos, out exitCoords))
            {
                CadetFreePrisoner(uid, comp, cadet, target, prisoner, now);
                return;
            }
        }

        if ((exitPos - self).Length() <= 2.2f)
        {
            CadetFreePrisoner(uid, comp, cadet, target, prisoner, now);
            return;
        }

        if (now >= cadet.NextRepath)
        {
            cadet.NextRepath = now + TimeSpan.FromSeconds(0.6f);
            GoTo(uid, comp, exitCoords, 1.2f, true);
        }
    }

    private void CadetFreePrisoner(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityUid target, CadetPrisonerComponent prisoner, TimeSpan now)
    {
        CadetStopPull(uid);
        HolsterSidearm(uid, cadet);
        _combat.SetInCombatMode(uid, false);

        if (TryComp<CuffableComponent>(target, out var cuffable) && cuffable.Container != null)
        {
            foreach (var cuff in cuffable.Container.ContainedEntities.ToArray())
            {
                _cuffs.Uncuff(target, uid, cuff, cuffable);

                if (TerminatingOrDeleted(cuff) || !_inventory.TryGetSlotEntity(uid, "belt", out var belt)
                    || !TryComp<StorageComponent>(belt.Value, out var storage))
                {
                    continue;
                }

                if (_container.IsEntityInContainer(cuff))
                    _container.TryRemoveFromContainer(cuff);

                if (!_container.Insert(cuff, storage.Container))
                    _hands.TryPickupAnyHand(uid, cuff, checkActionBlocker: false);
            }
        }

        RemComp<CadetPrisonerComponent>(target);
        _arrestImmune[target] = now + TimeSpan.FromSeconds(90);

        if (!HasComp<ActorComponent>(target) && TryComp<ResidentComponent>(target, out var targetComp))
        {
            targetComp.State = ResidentState.Idle;
            targetComp.PauseUntil = now + TimeSpan.FromSeconds(4);
            Say(target, targetComp, "cadet-freed", force: true);
        }

        Say(uid, comp, "cadet-released", NameOf(target), force: true);
        CadetEnd(uid, comp, cadet, now);
    }

    private bool CadetAssign(EntityUid prisoner, CadetPrisonerComponent data, CadetMode mode, EntityUid? preferred, TimeSpan now)
    {
        var map = Transform(prisoner).MapID;
        var pos = _transform.GetWorldPosition(prisoner);

        EntityUid? best = null;
        var bestDistance = float.MaxValue;

        var query = EntityQueryEnumerator<SecurityCadetComponent, ResidentComponent, TransformComponent>();
        while (query.MoveNext(out var id, out var cadet, out _, out var cx))
        {
            if (cadet.Mode != CadetMode.None || cadet.Reloading || cx.MapID != map
                || !_mobState.IsAlive(id) || HasComp<ZombieComponent>(id) || HasComp<ActorComponent>(id))
            {
                continue;
            }

            var distance = (_transform.GetWorldPosition(cx) - pos).LengthSquared();
            if (preferred == id)
                distance = -1f;

            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            best = id;
        }

        if (best is not { } chosen || bestDistance > 2500f)
            return false;

        var chosenCadet = Comp<SecurityCadetComponent>(chosen);
        var chosenComp = Comp<ResidentComponent>(chosen);

        StartCadetIncident(chosen, chosenComp, chosenCadet, prisoner, CadetIncident.Fight, mode, now);

        if (mode == CadetMode.Release)
        {
            chosenCadet.ReleasePhase = 0;
            chosenCadet.ReleaseFrom = _transform.GetWorldPosition(chosen);
            chosenCadet.ModeDeadline = now + TimeSpan.FromSeconds(150);
        }
        else
        {
            chosenCadet.SeatStarted = TimeSpan.Zero;
            chosenCadet.SeatChair = null;
            chosenCadet.SeatFails = 0;
            chosenCadet.SeatBad.Clear();
            chosenCadet.ModeDeadline = now + TimeSpan.FromSeconds(150);
        }

        chosenComp.Walking = true;
        data.Handler = chosen;
        data.OrphanSince = TimeSpan.Zero;
        return true;
    }

    private void UpdateCadets(TimeSpan now)
    {
        if (now < _nextCadetUpdate)
            return;

        _nextCadetUpdate = now + TimeSpan.FromSeconds(1);

        foreach (var key in _lastHit.Keys.ToArray())
        {
            if (!Exists(key) || now - _lastHit[key] > TimeSpan.FromSeconds(120))
            {
                _lastHit.Remove(key);
                _lastVictim.Remove(key);
            }
        }

        foreach (var key in _lastShot.Keys.ToArray())
        {
            if (!Exists(key) || now - _lastShot[key] > TimeSpan.FromSeconds(120))
                _lastShot.Remove(key);
        }

        foreach (var key in _arrestImmune.Keys.ToArray())
        {
            if (!Exists(key) || now >= _arrestImmune[key])
                _arrestImmune.Remove(key);
        }

        foreach (var key in _wanted.Keys.ToArray())
        {
            if (!Exists(key) || now >= _wanted[key].Until)
                _wanted.Remove(key);
        }

        var prisoners = new List<(EntityUid Uid, CadetPrisonerComponent Data)>();
        var query = EntityQueryEnumerator<CadetPrisonerComponent>();
        while (query.MoveNext(out var uid, out var data))
            prisoners.Add((uid, data));

        foreach (var (uid, data) in prisoners)
            UpdatePrisoner(uid, data, now);
    }

    private void UpdatePrisoner(EntityUid uid, CadetPrisonerComponent data, TimeSpan now)
    {
        if (TerminatingOrDeleted(uid) || !_mobState.IsAlive(uid))
        {
            if (!TerminatingOrDeleted(uid))
                RemComp<CadetPrisonerComponent>(uid);

            return;
        }

        var player = HasComp<ActorComponent>(uid);
        var handled = false;

        if (data.Handler is { } handler && Exists(handler) && _mobState.IsAlive(handler)
            && TryComp<SecurityCadetComponent>(handler, out var handlerCadet)
            && handlerCadet.Offender == uid && handlerCadet.Mode != CadetMode.None)
        {
            handled = true;
        }

        if (!data.Cuffed)
        {
            if (handled)
            {
                data.OrphanSince = TimeSpan.Zero;
            }
            else if (data.OrphanSince == TimeSpan.Zero)
            {
                data.OrphanSince = now;
            }
            else if (now - data.OrphanSince > TimeSpan.FromSeconds(5))
            {
                RemComp<CadetPrisonerComponent>(uid);
            }

            return;
        }

        if (!IsCuffed(uid))
        {
            RemComp<CadetPrisonerComponent>(uid);

            if (player)
                CadetRemember(uid, now);

            return;
        }

        if (data.Phase == PrisonerPhase.Transit)
        {
            if (handled)
            {
                data.OrphanSince = TimeSpan.Zero;
                return;
            }

            if (data.OrphanSince == TimeSpan.Zero)
            {
                data.OrphanSince = now;
                return;
            }

            if (now - data.OrphanSince > TimeSpan.FromSeconds(4))
            {
                var mode = data.ReleaseAt != TimeSpan.Zero && now >= data.ReleaseAt ? CadetMode.Release : CadetMode.Escort;
                if (!CadetAssign(uid, data, mode, data.Arrester, now) && now - data.OrphanSince > TimeSpan.FromSeconds(60))
                {
                    data.Phase = PrisonerPhase.Seated;
                    data.Chair = null;
                    data.ReleaseAt = now + CadetJailTime;
                }
            }

            return;
        }

        if (data.Chair is { } chair)
        {
            var seated = TryComp<BuckleComponent>(uid, out var buckle) && buckle.BuckledTo == chair;
            if (!seated && now < data.ReleaseAt)
            {
                RemComp<CadetPrisonerComponent>(uid);

                if (player)
                    CadetRemember(uid, now);

                return;
            }
        }

        if (now >= data.ReleaseAt && !handled)
        {
            data.ReleaseAt = now;
            CadetAssign(uid, data, CadetMode.Release, data.Arrester, now);
        }
    }

    private void PrisonerFreeze(EntityUid uid, ResidentComponent comp)
    {
        StopMoving(uid);
        comp.State = ResidentState.Idle;
        comp.Target = null;
        comp.Goal = null;
    }
}

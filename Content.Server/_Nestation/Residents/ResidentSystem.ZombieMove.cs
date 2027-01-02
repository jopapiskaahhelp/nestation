// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Storage.Components;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private sealed class RoamOption
    {
        public Vector2 Pos;
    }

    private bool ZombieStuck(EntityUid uid, ResidentComponent comp, Vector2 pos, TimeSpan now)
    {
        if (!TryComp<NPCSteeringComponent>(uid, out var steering) || steering.Status != SteeringStatus.Moving)
        {
            comp.LastPos = pos;
            comp.LastMoved = now;
            return false;
        }

        if (comp.LastPos is { } last && (last - pos).Length() < 0.15f)
        {
            if (now - comp.LastMoved < TimeSpan.FromSeconds(1.5f))
                return false;

            comp.LastMoved = now;
            return true;
        }

        comp.LastPos = pos;
        comp.LastMoved = now;
        return false;
    }

    private Vector2? ZombieTargetPos(ResidentComponent comp, ResidentZombieComponent z)
    {
        if (z.Prey is { } prey && Exists(prey))
            return _transform.GetWorldPosition(prey);

        if (z.LastKnown is { } known)
            return known;

        if (z.Noise is { } noise)
            return noise;

        return comp.RoamTarget;
    }

    private bool TryFindBlocker(EntityUid uid, MapId map, Vector2 pos, Vector2 dir, float length, out EntityUid blocker, out float distance)
    {
        blocker = default;
        distance = float.MaxValue;

        var ray = new CollisionRay(pos, dir, (int) CollisionGroup.MobMask);
        foreach (var hit in _physics.IntersectRay(map, ray, length, uid, false))
        {
            if (HasComp<MobStateComponent>(hit.HitEntity) || hit.Distance >= distance)
                continue;

            blocker = hit.HitEntity;
            distance = hit.Distance;
        }

        return distance < float.MaxValue;
    }

    private void AbandonTarget(ResidentComponent comp, ResidentZombieComponent z, TimeSpan now)
    {
        if (z.Prey is { } prey)
            comp.PreyIgnore[prey] = now + TimeSpan.FromSeconds(60);

        z.Prey = null;
        z.LastKnown = null;
        z.Noise = null;
        z.PatrolWaypoint = null;
        comp.RoamTarget = null;
    }

    private void EndSmash(EntityUid uid, ResidentComponent comp)
    {
        comp.Smash = null;
        comp.SmashHits = 0;
        comp.SmashProto = string.Empty;
        StopMoving(uid);
    }

    private bool ZombieHandleBlock(EntityUid uid, ResidentComponent comp, ResidentZombieComponent z, MapCoordinates map, TimeSpan now, bool noPath)
    {
        if (ZombieTargetPos(comp, z) is not { } target)
            return false;

        var to = target - map.Position;
        var dist = to.Length();
        if (dist < 1.2f)
            return false;

        if (!TryFindBlocker(uid, map.MapId, map.Position, to / dist, MathF.Min(dist, 40f), out var blocker, out var blockerDist))
            return false;

        if (!noPath && blockerDist > 2.5f)
            return false;

        var proto = ProtoOf(blocker);
        var breakable = HasComp<DamageableComponent>(blocker);
        if (!breakable)
            comp.Unbreakable.Add(proto);

        if (!breakable || comp.Unbreakable.Contains(proto) || _electrocution.IsElectrified(blocker))
            return false;

        RemComp<NPCMeleeCombatComponent>(uid);
        comp.Smash = blocker;
        comp.SmashProto = proto;
        comp.SmashHits = 0;
        comp.SmashStarted = now;
        ZombieSmashStep(uid, comp, z, map, now);
        return true;
    }

    private void ZombieSmashStep(EntityUid uid, ResidentComponent comp, ResidentZombieComponent z, MapCoordinates map, TimeSpan now)
    {
        if (comp.Smash is not { } blocker || !Exists(blocker))
        {
            if (comp.Smash != null && comp.SmashHits > 0)
                comp.Breakable.Add(comp.SmashProto);

            EndSmash(uid, comp);
            return;
        }

        if (now - comp.SmashStarted > TimeSpan.FromSeconds(25))
        {
            EndSmash(uid, comp);
            AbandonTarget(comp, z, now);
            return;
        }

        var blockerPos = _transform.GetWorldPosition(blocker);
        var to = blockerPos - map.Position;
        var dist = to.Length();

        if (TryComp<EntityStorageComponent>(blocker, out var storage))
        {
            if (storage.Open)
            {
                EndSmash(uid, comp);
                return;
            }

            if (dist <= 2f && _storage.TryOpenStorage(uid, blocker))
            {
                EndSmash(uid, comp);
                return;
            }
        }

        if (dist > 1.9f)
        {
            var stop = map.Position + to / dist * (dist - 1.3f);
            if (TryResolveNear(map.MapId, stop, out var coords))
            {
                GoTo(uid, comp, coords, 0.5f, false);
            }
            else
            {
                EndSmash(uid, comp);
                AbandonTarget(comp, z, now);
            }

            return;
        }

        StopMoving(uid);
        FaceToward(uid, blocker);

        if (!_melee.TryGetWeapon(uid, out var weaponUid, out var weapon) || weapon.NextAttack > now || !TryComp<CombatModeComponent>(uid, out var combat))
            return;

        _combat.SetInCombatMode(uid, true, combat);
        var hit = _melee.AttemptLightAttack(uid, weaponUid, weapon, blocker);
        _combat.SetInCombatMode(uid, false, combat);

        if (!hit)
            return;

        comp.SmashHits++;
        if (comp.SmashHits < (comp.Breakable.Contains(comp.SmashProto) ? 60 : 10))
            return;

        comp.Unbreakable.Add(comp.SmashProto);
        EndSmash(uid, comp);
        AbandonTarget(comp, z, now);
    }

    private Vector2? ZombiePickRoam(EntityUid uid, MapCoordinates map)
    {
        var pos = map.Position;
        var crowd = new List<Vector2>();
        var residents = EntityQueryEnumerator<ResidentComponent, TransformComponent>();
        while (residents.MoveNext(out var other, out _, out var otherXform))
        {
            if (other == uid || otherXform.MapID != map.MapId || HasComp<ZombieComponent>(other) || !_mobState.IsAlive(other))
                continue;

            crowd.Add(_transform.GetWorldPosition(otherXform));
        }

        var options = new List<(RoamOption Option, float Weight)>();

        void Consider(Vector2 point)
        {
            var dist = (point - pos).Length();
            if (dist < 12f)
                return;

            options.Add((new RoamOption { Pos = point }, JourneyWeight(dist) * (1f + 0.5f * CrowdAt(point, crowd))));
        }

        foreach (var info in _waypoints)
        {
            if (info.Map == map.MapId)
                Consider(info.Pos);
        }

        foreach (var poi in _pois)
        {
            if (poi.Map == map.MapId)
                Consider(poi.Pos);
        }

        foreach (var spot in _spots)
        {
            if (spot.Map == map.MapId && _random.Prob(0.3f))
                Consider(spot.Pos);
        }

        for (var i = 0; i < 6; i++)
        {
            var point = pos + _random.NextAngle().ToVec() * _random.NextFloat(20f, 60f);
            if (TryResolveFloor(map.MapId, point, out var coords))
                Consider(_transform.ToMapCoordinates(coords).Position);
        }

        return PickWeighted(options)?.Pos;
    }

    private void ZombieRoam(EntityUid uid, ResidentComponent comp, ResidentZombieComponent z, MapCoordinates map, TimeSpan now)
    {
        z.Tactic = ZombieTactic.Patrol;
        comp.Walking = z.Horde < 3;

        if (comp.RoamTarget is { } current)
        {
            if ((current - map.Position).Length() > 3f && now < comp.RoamUntil)
            {
                ZombieMove(uid, comp, map.MapId, current, 2f, comp.Walking);
                return;
            }

            comp.RoamTarget = null;
            comp.NextRoam = now + TimeSpan.FromSeconds(z.Horde >= 3 ? _random.NextFloat(1.5f, 4f) : _random.NextFloat(4f, 10f));
            return;
        }

        if (now < comp.NextRoam)
            return;

        if (ZombiePickRoam(uid, map) is not { } target)
        {
            comp.NextRoam = now + TimeSpan.FromSeconds(3);
            return;
        }

        comp.RoamTarget = target;
        comp.RoamUntil = now + TimeSpan.FromSeconds(90);
        ZombieMove(uid, comp, map.MapId, target, 2f, comp.Walking);
    }
}

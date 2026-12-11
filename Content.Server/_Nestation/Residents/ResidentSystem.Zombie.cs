// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared.Buckle.Components;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC;
using Content.Shared.Storage.Components;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private void ConvertToZombie(EntityUid uid, ResidentComponent comp)
    {
        var now = _timing.CurTime;

        RemComp<HTNComponent>(uid);
        StopAll(uid, comp);
        ReleaseSpot(uid, comp);
        comp.SitIntent = TimeSpan.Zero;

        if (comp.Seated)
        {
            comp.Seated = false;
            if (TryComp<BuckleComponent>(uid, out var buckle))
                _buckle.TryUnbuckle(new Entity<BuckleComponent?>(uid, buckle), uid, false);
        }

        if (comp.HiddenIn is { } locker && Exists(locker))
            _storage.TryOpenStorage(uid, locker);

        comp.HiddenIn = null;
        comp.Leaning = false;
        comp.ZombieAware = false;
        comp.Mode = SurvivalMode.None;
        comp.Pending.Clear();
        comp.State = ResidentState.Idle;

        EnsureComp<ActiveNPCComponent>(uid);

        var zombie = EnsureComp<ResidentZombieComponent>(uid);
        zombie.Born = now;
        zombie.Phase = _random.NextFloat(0f, MathF.PI * 2f);
        zombie.Slot = _random.Next(6);
        zombie.DodgeSide = _random.Prob(0.5f) ? 1 : -1;
        zombie.NextThink = now + TimeSpan.FromSeconds(_random.NextFloat(0.5f, 1.5f));
        zombie.LastPreySeen = now;

        var coords = _transform.GetMapCoordinates(uid);
        foreach (var witness in _lookup.GetEntitiesInRange<ResidentComponent>(coords, 11f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            var id = witness.Owner;
            if (id == uid || !_mobState.IsAlive(id) || HasComp<ZombieComponent>(id) || !_examine.InRangeUnOccluded(id, uid, 11f))
                continue;

            var friend = witness.Comp.Relations.TryGetValue(uid, out var relation) && relation.Affinity >= 30f;
            Respond(id, witness.Comp, friend ? "zombie-friend-turned" : "zombie-resident-turned", uid, 0.85f, Stimulus.Seen, NameOf(uid));
        }
    }

    private void ZombieHear(MapCoordinates source, float range)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ResidentZombieComponent, TransformComponent>();
        while (query.MoveNext(out _, out var zombie, out var xform))
        {
            if (xform.MapID != source.MapId)
                continue;

            if ((_transform.GetWorldPosition(xform) - source.Position).Length() > range)
                continue;

            zombie.Noise = source.Position;
            zombie.NoiseAt = now;
        }
    }

    private int PreyThreat(EntityUid prey)
    {
        var armed = ArmedId(prey);
        var combat = _combat.IsInCombatMode(prey);

        if (armed == "saw-armed-gun")
            return combat ? 2 : 1;

        if (armed != null)
            return combat ? 1 : 0;

        return 0;
    }

    private void ZombieMove(EntityUid uid, ResidentComponent comp, MapId map, Vector2 target, float range, bool walk)
    {
        if (!TryResolveNear(map, target, out var coords))
            return;

        GoTo(uid, comp, coords, range, walk);
    }

    private void ZombieThink(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (!TryComp<ResidentZombieComponent>(uid, out var z) || now < z.NextThink)
            return;

        z.NextThink = now + TimeSpan.FromSeconds(0.3f + _random.NextFloat(0f, 0.1f));

        if (IsObstacleBusy(uid))
            return;

        if (TryComp<NPCSteeringComponent>(uid, out var steering) && steering.Status == SteeringStatus.NoPath)
        {
            StopMoving(uid);
            z.Noise = null;
            z.PatrolWaypoint = null;
            z.LastKnown = null;
        }

        var map = _transform.GetMapCoordinates(uid, xform);
        var pos = map.Position;
        var hp = HealthFraction(uid);

        var allies = new List<(EntityUid Id, Vector2 Pos)>();
        foreach (var other in _lookup.GetEntitiesInRange<ZombieComponent>(map, 16f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other.Owner == uid || !_mobState.IsAlive(other.Owner))
                continue;

            allies.Add((other.Owner, _transform.GetWorldPosition(other.Owner)));
        }

        z.Horde = allies.Count + 1;
        var leader = uid;
        foreach (var (id, _) in allies)
        {
            if (id.Id < leader.Id)
                leader = id;
        }

        z.Leader = leader == uid ? null : leader;

        ZombieFindPrey(uid, z, map, now);

        if (z.RetreatUntil > now)
        {
            ZombieRetreat(uid, comp, z, map, allies);
            return;
        }

        if (z.Prey is { } preyCheck && hp < 0.35f && PreyThreat(preyCheck) >= 1)
        {
            z.RetreatUntil = now + TimeSpan.FromSeconds(8);
            ZombieRetreat(uid, comp, z, map, allies);
            return;
        }

        if (z.Prey is { } prey)
        {
            ZombieHunt(uid, comp, z, map, prey, now);
            return;
        }

        RemComp<NPCMeleeCombatComponent>(uid);

        if (z.LastKnown is { } known && now - z.LastKnownAt < TimeSpan.FromSeconds(40))
        {
            z.Tactic = ZombieTactic.Track;
            comp.Walking = false;
            if ((known - pos).Length() < 2f)
            {
                z.LastKnown = null;
                z.LurkUntil = now + TimeSpan.FromSeconds(_random.NextFloat(15f, 35f));
                StopMoving(uid);
            }
            else
            {
                ZombieMove(uid, comp, map.MapId, known, 1f, false);
            }

            return;
        }

        if (z.Noise is { } noise && now - z.NoiseAt < TimeSpan.FromSeconds(60))
        {
            z.Tactic = ZombieTactic.Investigate;
            comp.Walking = z.Horde < 3;
            if ((noise - pos).Length() < 3f)
            {
                z.Noise = null;
                z.LurkUntil = now + TimeSpan.FromSeconds(_random.NextFloat(10f, 25f));
                StopMoving(uid);
            }
            else
            {
                ZombieMove(uid, comp, map.MapId, noise, 2f, comp.Walking);
            }

            return;
        }

        ZombieIdle(uid, comp, z, map, allies, now);
    }

    private void ZombieFindPrey(EntityUid uid, ResidentZombieComponent z, MapCoordinates map, TimeSpan now)
    {
        EntityUid? best = null;
        var bestScore = float.MinValue;

        foreach (var (other, state) in _lookup.GetEntitiesInRange<MobStateComponent>(map, 12f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other == uid || state.CurrentState == MobState.Dead)
                continue;

            if (HasComp<ZombieComponent>(other) || HasComp<ZombieImmuneComponent>(other) || !HasComp<HumanoidProfileComponent>(other))
                continue;

            if (!_examine.InRangeUnOccluded(uid, other, 12f))
                continue;

            var dist = (_transform.GetWorldPosition(other) - map.Position).Length();
            var score = 10f - dist;
            if (HealthFraction(other) < 0.5f)
                score += 3f;

            if (state.CurrentState == MobState.Critical)
                score += 4f;

            var threat = PreyThreat(other);
            if (threat == 0)
                score += 2f;
            else if (threat == 2)
                score -= 3f;

            if (z.Prey == other)
                score += 2f;

            if (score <= bestScore)
                continue;

            bestScore = score;
            best = other;
        }

        if (best is { } found)
        {
            z.Prey = found;
            z.LastKnown = _transform.GetWorldPosition(found);
            z.LastKnownAt = now;
            z.LastPreySeen = now;
            return;
        }

        if (z.Prey is { } old && (!Exists(old) || !_mobState.IsAlive(old) || now - z.LastPreySeen > TimeSpan.FromSeconds(3)))
            z.Prey = null;

        if (z.Prey == null && z.Leader is { } leader && TryComp<ResidentZombieComponent>(leader, out var leaderZ)
            && leaderZ.Prey is { } shared && Exists(shared) && _mobState.IsAlive(shared)
            && (_transform.GetWorldPosition(shared) - map.Position).Length() < 20f)
        {
            z.Prey = shared;
            z.LastKnown = _transform.GetWorldPosition(shared);
            z.LastKnownAt = now;
            z.LastPreySeen = now;
        }
    }

    private void ZombieHunt(EntityUid uid, ResidentComponent comp, ResidentZombieComponent z, MapCoordinates map, EntityUid prey, TimeSpan now)
    {
        var pos = map.Position;
        var preyPos = _transform.GetWorldPosition(prey);
        var to = preyPos - pos;
        var dist = to.Length();
        var dir = dist > 0.01f ? to / dist : new Vector2(1f, 0f);
        var perp = new Vector2(-dir.Y, dir.X);
        var threat = PreyThreat(prey);
        var preyHp = HealthFraction(prey);

        z.LastKnown = preyPos;
        z.LastKnownAt = now;

        if (threat == 2 && z.Horde < 3 && preyHp > 0.5f && dist > 3.5f)
        {
            z.Tactic = ZombieTactic.Stalk;
            comp.Walking = true;
            RemComp<NPCMeleeCombatComponent>(uid);

            if (now >= z.NextReplan)
            {
                z.NextReplan = now + TimeSpan.FromSeconds(6);
                z.DodgeSide = -z.DodgeSide;
            }

            var rel = Angle.FromDegrees(35 * z.DodgeSide).RotateVec(-dir) * 8f;
            ZombieMove(uid, comp, map.MapId, preyPos + rel, 1.5f, true);
            return;
        }

        z.Tactic = ZombieTactic.Charge;
        comp.Walking = false;

        if (dist <= 2.8f)
        {
            var melee = EnsureComp<NPCMeleeCombatComponent>(uid);
            melee.Target = prey;
            melee.MissChance = 0.1f;
            return;
        }

        RemComp<NPCMeleeCombatComponent>(uid);

        var goal = preyPos;

        if (threat >= 1 && dist > 3f && dist < 14f)
        {
            var amplitude = threat == 2 ? 2.7f : 1.8f;
            goal += perp * MathF.Sin(z.Phase + (float) now.TotalSeconds * 3.2f) * amplitude;
        }

        if (z.Horde >= 2 && z.Leader != null && dist > 3f)
        {
            var angle = Angle.FromDegrees((z.Slot - 2.5f) * 40f);
            goal = preyPos + angle.RotateVec(-dir) * MathF.Min(3.5f, dist * 0.6f);
        }

        if (z.DodgeUntil > now && dist > 1.6f)
            goal = pos + perp * z.DodgeSide * 2.5f + dir * 0.5f;

        ZombieMove(uid, comp, map.MapId, goal, 0.6f, false);
    }

    private void ZombieRetreat(EntityUid uid, ResidentComponent comp, ResidentZombieComponent z, MapCoordinates map, List<(EntityUid Id, Vector2 Pos)> allies)
    {
        z.Tactic = ZombieTactic.Retreat;
        comp.Walking = false;
        RemComp<NPCMeleeCombatComponent>(uid);

        var pos = map.Position;
        Vector2 target;

        if (allies.Count > 0)
        {
            var sum = Vector2.Zero;
            foreach (var (_, allyPos) in allies)
                sum += allyPos;

            target = sum / allies.Count;
        }
        else if (z.Prey is { } prey && Exists(prey))
        {
            var away = pos - _transform.GetWorldPosition(prey);
            target = pos + (away.LengthSquared() > 0.01f ? Vector2.Normalize(away) : new Vector2(1f, 0f)) * 14f;
        }
        else
        {
            target = pos + _random.NextAngle().ToVec() * 12f;
        }

        ZombieMove(uid, comp, map.MapId, target, 2f, false);
    }

    private void ZombieIdle(EntityUid uid, ResidentComponent comp, ResidentZombieComponent z, MapCoordinates map, List<(EntityUid Id, Vector2 Pos)> allies, TimeSpan now)
    {
        var pos = map.Position;

        if (z.Leader is { } leader && Exists(leader) && _mobState.IsAlive(leader))
        {
            var leaderPos = _transform.GetWorldPosition(leader);
            var distance = (leaderPos - pos).Length();
            z.Tactic = ZombieTactic.Gather;

            if (distance > 4.5f)
            {
                var offset = Angle.FromDegrees(z.Slot * 60f).RotateVec(new Vector2(2.5f, 0f));
                comp.Walking = distance < 9f;
                ZombieMove(uid, comp, map.MapId, leaderPos + offset, 2.5f, comp.Walking);
            }
            else
            {
                StopMoving(uid);
            }

            return;
        }

        if (allies.Count == 0)
        {
            EntityUid? nearest = null;
            var nearestDist = 40f;
            foreach (var other in _lookup.GetEntitiesInRange<ZombieComponent>(map, 40f, LookupFlags.Dynamic | LookupFlags.Uncontained))
            {
                if (other.Owner == uid || !_mobState.IsAlive(other.Owner))
                    continue;

                var dist = (_transform.GetWorldPosition(other.Owner) - pos).Length();
                if (dist >= nearestDist)
                    continue;

                nearestDist = dist;
                nearest = other.Owner;
            }

            if (nearest is { } gather && nearestDist > 6f)
            {
                z.Tactic = ZombieTactic.Gather;
                comp.Walking = false;
                ZombieMove(uid, comp, map.MapId, _transform.GetWorldPosition(gather), 3f, false);
                return;
            }
        }

        if (z.LurkUntil > now)
        {
            z.Tactic = ZombieTactic.Lurk;
            return;
        }

        if (z.Horde < 3 && now - z.LastPreySeen > TimeSpan.FromSeconds(60) && now >= z.NextPatrol && _random.Prob(0.3f))
        {
            if (TryFindWallSpot(uid, 14f, out var spot, out _))
            {
                z.Tactic = ZombieTactic.Lurk;
                z.LurkUntil = now + TimeSpan.FromSeconds(_random.NextFloat(30f, 70f));
                z.NextPatrol = z.LurkUntil + TimeSpan.FromSeconds(2);
                comp.Walking = true;
                GoTo(uid, comp, spot, 0.4f, true);
                return;
            }
        }

        z.Tactic = ZombieTactic.Patrol;
        comp.Walking = z.Horde < 3;

        if (now < z.NextPatrol)
            return;

        var current = z.PatrolWaypoint is { } wp ? FindWaypoint(wp) : null;
        if (current != null && (current.Pos - pos).Length() > 2.5f)
        {
            ZombieMove(uid, comp, map.MapId, current.Pos, 1.5f, comp.Walking);
            return;
        }

        var options = new List<WaypointInfo>();
        foreach (var info in _waypoints)
        {
            if (info.Map == map.MapId && info.Uid != z.PatrolWaypoint && (info.Pos - pos).Length() > 6f)
                options.Add(info);
        }

        if (options.Count == 0)
        {
            z.NextPatrol = now + TimeSpan.FromSeconds(5);
            return;
        }

        var pick = _random.Pick(options);
        z.PatrolWaypoint = pick.Uid;
        z.NextPatrol = now + TimeSpan.FromSeconds(_random.NextFloat(6f, 14f));
        ZombieMove(uid, comp, map.MapId, pick.Pos, 1.5f, comp.Walking);
    }
}

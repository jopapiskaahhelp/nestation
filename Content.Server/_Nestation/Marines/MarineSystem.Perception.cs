// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server._Nestation.NorthKoreanGuard;
using Content.Server._Nestation.XenoHive;
using Content.Server.NPC.HTN;
using Content.Shared._Nestation.XenoHive;
using Content.Shared.Chemistry.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Item;
using Content.Shared.Light.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineSystem
{
    public enum FiringLaneResult : byte
    {
        Clear,
        BlockedByObstacle,
        BlockedByAlly,
    }

    private bool IsValidTarget(EntityUid target)
    {
        if (TerminatingOrDeleted(target))
            return false;

        if (TryComp<MobStateComponent>(target, out var state))
            return state.CurrentState != MobState.Dead;

        if (TryComp<DoorComponent>(target, out var door))
            return door.State == DoorState.Closed;

        return true;
    }

    private bool IsEnemy(MarineComponent self, EntityUid other)
    {
        if (self.Passive || !HasComp<MobStateComponent>(other) || _mobState.IsDead(other))
            return false;

        if (self.Team == "north" && HasComp<ActorComponent>(other))
            return _reaction.IsPlayerEnemy(other);

        if (self.Team == "south" && HasComp<NorthKoreanGuardComponent>(other))
            return true;

        if (TryComp<MarineComponent>(other, out var marine))
            return !marine.Neutral && marine.Team != self.Team;

        return self.TargetXeno && IsXenoMob(other);
    }

    private bool IsFriendly(MarineComponent self, EntityUid other)
    {
        if (TryComp<MarineComponent>(other, out var marine))
            return !marine.Neutral && marine.Team == self.Team;

        if (self.Team == "north" && HasComp<NorthKoreanGuardComponent>(other))
            return true;

        if (self.Team == "south" && HasComp<ActorComponent>(other))
            return _reaction.IsSouthPlayer(other);

        return false;
    }

    private bool IsXenoMob(EntityUid uid)
    {
        return HasComp<MobStateComponent>(uid)
               && (HasComp<XenoCasteComponent>(uid) || HasComp<XenoHiveMemberComponent>(uid))
               && !_mobState.IsDead(uid);
    }

    private bool IsHostileStructure(EntityUid uid)
    {
        if (HasComp<MobStateComponent>(uid) || HasComp<ItemComponent>(uid) || HasComp<MarineComponent>(uid))
            return false;

        if (TryComp<DoorComponent>(uid, out var door))
            return HasComp<XenoOnlyDoorComponent>(uid) && door.State == DoorState.Closed;

        var id = MetaData(uid).EntityPrototype?.ID;
        var turret = HasComp<HTNComponent>(uid)
                     || (id != null && id.Contains("Turret", StringComparison.OrdinalIgnoreCase));

        if (!turret)
            return false;

        return HasComp<XenoHiveStructureComponent>(uid)
               || (id != null && id.Contains("Xeno", StringComparison.OrdinalIgnoreCase));
    }

    private bool IsOccludedBySmoke(Vector2 from, Vector2 to, MapId map)
    {
        return _director.IsOccludedBySmokeCached(from, to, map);
    }

    private bool IsWithinVisionOrAwareness(EntityUid uid, MarineComponent comp, Vector2 from, Vector2 targetPos, float dist)
    {
        // Close targets (footsteps/peripheral) are always noticed quickly
        if (dist <= 5.5f)
            return true;

        // Alerted soldiers or soldiers currently in combat scan 360 degrees
        if (comp.Alertness >= 0.4f || comp.Target != null)
            return true;

        // Unalerted soldiers have a ~150° forward cone; beyond that they need closer range or acoustic cue
        var facing = _transform.GetWorldRotation(uid).ToWorldVec();
        var toTarget = (targetPos - from) / dist;
        var dot = Vector2.Dot(facing, toTarget);

        // ~150 degree cone (cos 75° ≈ 0.26)
        return dot >= 0.22f || dist <= 9f;
    }

    private float ComputeContactThreat(EntityUid self, MarineComponent comp, EntityUid target, float dist)
    {
        var threat = 12f - MathF.Min(dist, 22f) * 0.4f;

        if (TryComp<MarineComponent>(target, out var tm))
        {
            if (tm.Emplacement != null || tm.TacticalRole == MarineRole.Gunner)
                threat += 12f; // MG nests are priority #1 threats!
            else if (tm.TacticalRole == MarineRole.Elite)
                threat += 8f;
            else if (tm.TacticalRole == MarineRole.Officer)
                threat += 7f;
            else if (tm.TacticalRole == MarineRole.Marksman)
                threat += 6f;

            // Enemy actively aiming at us is urgent
            if (tm.Target == self)
                threat += 9f;
        }
        else if (HasComp<ActorComponent>(target))
        {
            threat += 7f;
            // Armed player holding gun is a high threat
            foreach (var held in _hands.EnumerateHeld(target))
            {
                if (HasComp<GunComponent>(held))
                {
                    threat += 5f;
                    break;
                }
            }
        }
        else if (HasComp<NorthKoreanGuardComponent>(target))
        {
            threat += 5f;
        }

        // Finishing off wounded/critical enemies
        if (HasComp<MobStateComponent>(target))
        {
            if (_mobState.IsCritical(target))
                threat -= 6f; // Prioritize active upright shooters over already downed targets!
            else if (DamageFraction(target) > 0.5f)
                threat += 3f;
        }

        return threat;
    }

    private float ScoreTargetCandidate(EntityUid self, MarineComponent comp, MarineSquad? squad, Vector2 selfPos, EntityUid target, Vector2 targetPos, float dist)
    {
        var doctrine = GetDoctrine(comp);
        var score = ComputeContactThreat(self, comp, target, dist);

        // Reward targets within this weapon's optimal effective band
        var rangePenalty = MathF.Abs(dist - doctrine.OptimalRange) * 0.45f;
        score -= rangePenalty;

        // Close-quarters danger bonus (don't ignore someone rushing your face!)
        if (dist < 4.5f)
            score += (4.5f - dist) * 3.5f;

        // Officer Focus Fire designation: entire squad concentrates fire on the designated high-value target!
        if (squad?.FocusTarget == target)
            score += 14f;

        // Player-designated Attack/Suppress sector priority
        if (squad is { Order: MarineSquadOrder.PlayerAttack or MarineSquadOrder.PlayerSuppress }
            && (targetPos - squad.PlayerOrderPos).LengthSquared() < 10f * 10f)
        {
            score += 6.5f;
        }

        // Marksmen specifically hunt MG gunners & officers at long range
        if (comp.TacticalRole == MarineRole.Marksman && TryComp<MarineComponent>(target, out var tm)
            && (tm.TacticalRole is MarineRole.Gunner or MarineRole.Officer or MarineRole.Elite))
        {
            score += 9f;
        }

        // Target focus hysteresis (prevents jittery switching every 0.24s)
        if (comp.Target == target)
            score += 5.5f;

        return score;
    }

    private void AcquireTarget(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        if (comp.Ignored.Count > 0)
        {
            _expiredIgnored.Clear();
            foreach (var (ent, until) in comp.Ignored)
            {
                if (now >= until || !Exists(ent))
                    _expiredIgnored.Add(ent);
            }

            for (var i = 0; i < _expiredIgnored.Count; i++)
                comp.Ignored.Remove(_expiredIgnored[i]);
        }

        if (comp.Target is { } existing && comp.EngageSince != TimeSpan.Zero
            && !HasComp<MobStateComponent>(existing) && (now - comp.EngageSince).TotalSeconds > 7.0)
        {
            comp.Ignored[existing] = now + TimeSpan.FromSeconds(10);
            comp.Target = null;
        }

        var doctrine = GetDoctrine(comp);
        var squad = _director.GetSquad(comp.SquadId);
        // Human viewport parity: strictly capped to weapon doctrine range (7.5-11.5 tiles) so bots NEVER shoot from off-screen!
        var visionRange = doctrine.MaxRange;
        var coords = new MapCoordinates(pos, map);
        var flags = LookupFlags.Static | LookupFlags.Dynamic | LookupFlags.Uncontained;

        _targetCandidates.Clear();
        _seenStructures.Clear();

        foreach (var (ent, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, visionRange, flags))
        {
            if (ent == uid || comp.Ignored.ContainsKey(ent) || !IsEnemy(comp, ent))
                continue;

            var entPos = _transform.GetWorldPosition(ent);
            var dist = (entPos - pos).Length();
            var effectiveRange = GetEffectiveSpotRange(ent, entPos, map, visionRange, now);
            if (dist > effectiveRange)
                continue;

            if (!IsWithinVisionOrAwareness(uid, comp, pos, entPos, dist))
                continue;

            var score = ScoreTargetCandidate(uid, comp, squad, pos, ent, entPos, dist);
            _targetCandidates.Add((ent, score, entPos));
        }

        if (comp.TargetXenoStructures)
        {
            foreach (var (ent, _) in _lookup.GetEntitiesInRange<XenoHiveStructureComponent>(coords, comp.ShootRange, flags))
                TryAddStructure(comp, pos, ent);

            foreach (var (ent, _) in _lookup.GetEntitiesInRange<HTNComponent>(coords, comp.ShootRange, flags))
                TryAddStructure(comp, pos, ent);

            foreach (var (ent, _) in _lookup.GetEntitiesInRange<NpcFactionMemberComponent>(coords, comp.ShootRange, flags))
                TryAddStructure(comp, pos, ent);
        }

        // Check acoustic awareness if no visual contacts immediately nearby
        if (_targetCandidates.Count == 0)
        {
            comp.Target = null;
            comp.EngageSince = TimeSpan.Zero;

            if (_director.TryGetNearestHostileSound(comp.Team, pos, map, 24f, 4.5f, now, out var sound))
            {
                comp.Alertness = MathF.Min(1f, comp.Alertness + 0.45f);
                if (comp.HeardPoint == null || (now - sound.Time).TotalSeconds < 1.5)
                {
                    comp.HeardPoint = sound.Position + new Vector2(_random.NextFloat(-2f, 2f), _random.NextFloat(-2f, 2f));
                    comp.HeardUntil = now + TimeSpan.FromSeconds(10);
                }
            }

            return;
        }

        // Sort descending by tactical priority score
        _targetCandidates.Sort((a, b) => b.Score.CompareTo(a.Score));

        var tested = 0;
        var hadTargetBefore = comp.Target != null;

        for (var i = 0; i < _targetCandidates.Count && tested < 4; i++)
        {
            var (ent, _, entPos) = _targetCandidates[i];
            tested++;

            if (IsOccludedBySmoke(pos, entPos, map))
            {
                // MG gunners & suppressors keep blind-suppressing a recently spotted enemy who just popped smoke!
                if (doctrine.PrefersSuppress && (comp.MemTarget == ent || (now - comp.LastSeen).TotalSeconds < 4.5))
                {
                    comp.SuppressPos = entPos;
                    comp.SuppressUntil = now + TimeSpan.FromSeconds(3.2f);
                }

                continue;
            }

            var lane = CheckFiringLane(uid, comp, pos, ent, map, out var sidestep);
            if (lane == FiringLaneResult.BlockedByObstacle)
                continue;

            if (lane == FiringLaneResult.BlockedByAlly)
            {
                // Still spot & remember the enemy, and schedule a lateral sidestep to clear our firing lane!
                if (!comp.Static && sidestep != Vector2.Zero && now >= comp.SidestepUntil)
                {
                    comp.SidestepDir = sidestep;
                    comp.SidestepUntil = now + TimeSpan.FromSeconds(0.55);
                }

                // If another unobstructed candidate exists, prefer it; otherwise keep tracking this one
                if (tested < 6 && i + 1 < _targetCandidates.Count)
                    continue;
            }

            if (comp.Target != ent)
            {
                var prevTarget = comp.Target;
                comp.Target = ent;
                comp.EngageSince = now;
                comp.BurstLeft = 0;
                comp.ShotsInBurst = 0;
                if (comp.ZeroedTarget != ent)
                {
                    comp.ZeroedTarget = ent;
                    comp.ConsecutiveShotsOnTarget = 0;
                }

                // Human-like reaction delay (0.45-0.90s, +0.35s if flanked from behind/side -> zero instant PvE aimbot!)
                var facing = _transform.GetWorldRotation(uid).ToWorldVec();
                var dirTo = entPos - pos;
                var len = dirTo.Length();
                var dot = len > 0.1f ? Vector2.Dot(facing, dirTo / len) : 1f;
                var surpriseExtra = dot < 0.3f ? 0.35f : 0f;
                var skillFactor = MathHelper.Lerp(1.20f, 0.72f, comp.EffectiveSkill);
                var alertFactor = comp.Alertness > 0.5f ? 0.85f : 1.05f;
                var ambushFactor = 1.0f;

                // Coordinated North Ambush Spring! Whole squad opens fire together when enemy steps into killzone!
                if (squad is { Order: MarineSquadOrder.Ambush } && len <= 10.0f)
                {
                    ambushFactor = 0.75f;
                    if (squad.AmbushArmed && (now - squad.AmbushSpringAt).TotalSeconds > 10.0)
                    {
                        squad.AmbushArmed = false;
                        squad.AmbushSpringAt = now;
                        _director.TrySayTactical(uid, comp, TacticalCommsKind.AmbushSpring, entPos, now, urgent: true);

                        foreach (var member in squad.Members)
                        {
                            if (member == uid || !TryComp<MarineComponent>(member, out var mComp))
                                continue;
                            mComp.Alertness = 1f;
                            mComp.AimReadyAt = now + TimeSpan.FromSeconds(0.38f);
                        }
                    }
                }

                var baseReaction = _random.NextFloat(0.55f, 0.95f);
                var aimDelay = baseReaction * skillFactor * alertFactor * ambushFactor + surpriseExtra;
                if (now < comp.ConcussedUntil)
                    aimDelay += 0.55f;

                comp.AimReadyAt = now + TimeSpan.FromSeconds(Math.Clamp(aimDelay, 0.42f, 1.35f));
                comp.TrackedTarget = ent;
                comp.TrackedPos = entPos;
                comp.TrackedVel = TryComp<PhysicsComponent>(ent, out var tBody) ? tBody.LinearVelocity : Vector2.Zero;
                comp.TrackedAt = now;

                // Vocalize first contact or heavy emplacement contact
                if (!hadTargetBefore && prevTarget == null)
                {
                    var heavy = TryComp<MarineComponent>(ent, out var em) && (em.Emplacement != null || em.TacticalRole == MarineRole.Gunner);
                    _director.TrySayTactical(uid, comp, heavy ? TacticalCommsKind.ContactHeavy : TacticalCommsKind.Contact, entPos, now);
                }
            }

            return;
        }

        // Enemies are in range, but behind cover — remember closest one for flanking/grenades/suppression!
        var top = _targetCandidates[0];
        if (HasComp<MobStateComponent>(top.Ent) && !IsOccludedBySmoke(pos, top.Pos, map))
        {
            comp.Alertness = MathF.Min(1f, comp.Alertness + 0.2f);
            if ((now - comp.MemSeen).TotalSeconds > 3.0 && (top.Pos - pos).Length() < 12f)
            {
                comp.HeardPoint = top.Pos;
                comp.HeardUntil = now + TimeSpan.FromSeconds(8);
            }
        }

        comp.Target = null;
        comp.EngageSince = TimeSpan.Zero;
    }

    private float GetEffectiveSpotRange(EntityUid target, Vector2 targetPos, MapId map, float baseRange, TimeSpan now)
    {
        // Night stealth / light discipline for players: flashlight OFF & quiet = spotted only within ~6.5 tiles!
        if (!HasComp<ActorComponent>(target))
            return baseRange;

        if (HasActiveLightSource(target))
            return baseRange;

        // If the player just fired a weapon within 2.8s (muzzle flash!), they are visible at full viewport range!
        if (_director.TryGetNearestAnyShot(targetPos, map, 2.2f, 2.8f, now, out _))
            return baseRange;

        return MathF.Min(baseRange, 6.5f);
    }

    private bool HasActiveLightSource(EntityUid mob)
    {
        if (TryComp<PointLightComponent>(mob, out var selfLight) && selfLight.Enabled)
            return true;

        foreach (var slot in new[] { "pocket1", "pocket2", "head", "outerClothing" })
        {
            if (_inventory.TryGetSlotEntity(mob, slot, out var item)
                && TryComp<HandheldLightComponent>(item, out var hl)
                && hl.Activated)
            {
                return true;
            }
        }

        foreach (var held in _hands.EnumerateHeld(mob))
        {
            if (TryComp<HandheldLightComponent>(held, out var hl) && hl.Activated)
                return true;
        }

        return false;
    }

    private void TryAddStructure(MarineComponent comp, Vector2 pos, EntityUid ent)
    {
        if (!_seenStructures.Add(ent) || comp.Ignored.ContainsKey(ent) || HasComp<MobStateComponent>(ent))
            return;

        if (!IsHostileStructure(ent))
            return;

        var entPos = _transform.GetWorldPosition(ent);
        var dist = (entPos - pos).Length();
        var isDoor = HasComp<DoorComponent>(ent);

        if (isDoor && dist > DoorTargetRange)
            return;

        // Score higher for turrets than closed doors
        var score = isDoor ? 2f - dist * 0.2f : 11f - dist * 0.35f;
        _targetCandidates.Add((ent, score, entPos));
    }

    private void UpdateTargetTracking(MarineComponent comp, EntityUid target, Vector2 targetPos, TimeSpan now)
    {
        if (TryComp<PhysicsComponent>(target, out var body))
        {
            comp.TrackedVel = Vector2.Lerp(comp.TrackedVel, body.LinearVelocity, 0.55f);
        }
        else if (comp.TrackedTarget == target)
        {
            var dt = (float) (now - comp.TrackedAt).TotalSeconds;
            if (dt > 0.04f && dt < 1.0f)
                comp.TrackedVel = Vector2.Lerp(comp.TrackedVel, (targetPos - comp.TrackedPos) / dt, 0.45f);
        }
        else
        {
            comp.TrackedVel = Vector2.Zero;
        }

        comp.TrackedTarget = target;
        comp.TrackedPos = targetPos;
        comp.TrackedAt = now;
    }

    private void UpdateMemory(MarineComponent comp, EntityUid target, Vector2 targetPos, TimeSpan now)
    {
        if (comp.MemTarget == target)
        {
            var dt = (float) (now - comp.MemSeen).TotalSeconds;
            if (dt > 0.05f && dt < 1.5f)
                comp.MemVel = Vector2.Lerp(comp.MemVel, (targetPos - comp.MemPos) / dt, 0.5f);
        }
        else
        {
            comp.MemVel = Vector2.Zero;
            comp.MemTrail.Clear();
        }

        comp.MemTarget = target;
        comp.MemPos = targetPos;
        comp.MemSeen = now;

        if (comp.MemTrail.Count == 0 || (comp.MemTrail[^1] - targetPos).Length() > 2f)
        {
            comp.MemTrail.Add(targetPos);
            if (comp.MemTrail.Count > 10)
                comp.MemTrail.RemoveAt(0);
        }
    }

    private bool HasClearShot(EntityUid self, MarineComponent comp, Vector2 from, EntityUid target, MapId map)
    {
        return CheckFiringLane(self, comp, from, target, map, out _) == FiringLaneResult.Clear;
    }

    private FiringLaneResult CheckFiringLane(
        EntityUid self,
        MarineComponent comp,
        Vector2 from,
        EntityUid target,
        MapId map,
        out Vector2 sidestepDir)
    {
        sidestepDir = Vector2.Zero;
        var to = _transform.GetWorldPosition(target);
        var delta = to - from;
        var dist = delta.Length();

        if (dist < 0.55f)
            return FiringLaneResult.Clear;

        var dir = delta / dist;
        var perp = new Vector2(-dir.Y, dir.X);
        var allyBlocked = false;
        var allyCrossSum = 0f;

        // Center ray checks obstacles + allies; flank rays (+-0.38m) ensure wide safety margin around friendly troops/players!
        for (var i = -1; i <= 1; i++)
        {
            var origin = from + perp * (i * 0.38f);
            var ray = new CollisionRay(origin, dir, ShotMask);

            foreach (var result in _physics.IntersectRay(map, ray, dist, self, false))
            {
                var hit = result.HitEntity;
                if (hit == target || hit == self)
                    continue;

                if (TryComp<DoorComponent>(hit, out var door) && door.State == DoorState.Open)
                    continue;

                if (result.Distance > dist - 0.35f)
                    continue;

                if (HasComp<MobStateComponent>(hit))
                {
                    if (_mobState.IsDead(hit))
                        continue;

                    if (IsEnemy(comp, hit))
                        continue;

                    // Friendly or neutral civilian in firing line!
                    allyBlocked = true;
                    var hitPos = _transform.GetWorldPosition(hit);
                    allyCrossSum += Vector2.Dot(hitPos - from, perp);
                    continue;
                }

                // Only center ray rejects walls/cover; side rays shouldn't reject shooting tightly past a corner!
                if (i == 0)
                    return FiringLaneResult.BlockedByObstacle;
            }
        }

        if (allyBlocked)
        {
            // Step to the opposite side of whichever way the blocking ally is offset
            sidestepDir = allyCrossSum >= 0f ? -perp : perp;
            return FiringLaneResult.BlockedByAlly;
        }

        return FiringLaneResult.Clear;
    }

    private bool HasLineOfSightToPoint(EntityUid self, MapId map, Vector2 from, Vector2 to)
    {
        var delta = to - from;
        var len = delta.Length();
        if (len < 0.45f)
            return true;

        return !Cast(null, map, from, delta / len, len - 0.25f, ShotMask, self, out _, out _);
    }
}

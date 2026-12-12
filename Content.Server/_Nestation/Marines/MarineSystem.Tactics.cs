// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineSystem
{
    private static readonly SoundPathSpecifier BandageStartSound = new("/Audio/Items/Medical/brutepack_begin.ogg");
    private static readonly SoundPathSpecifier BandageDoneSound = new("/Audio/Items/Medical/brutepack_end.ogg");
    private static readonly SoundPathSpecifier InjectorSound = new("/Audio/Items/Medical/jet_injector.ogg");

    // =========================================================================
    // MASTER TACTICAL DECISION ENGINE
    // =========================================================================

    private Vector2? DecideTacticalGoal(
        EntityUid uid,
        MarineComponent comp,
        MarineSquad? squad,
        Vector2 pos,
        MapId map,
        bool hasTarget,
        Vector2 targetPos,
        float targetDist,
        float suppression,
        float dmgFrac,
        TimeSpan now)
    {
        if (comp.Static)
        {
            comp.TacticalMode = MarineTacticalMode.Hold;
            return null;
        }

        var doctrine = GetDoctrine(comp);
        comp.Running = true;

        // -1. Bailed-out open MG gunner returns & vaults back into sandbag nest once blast clears!
        if (comp.BailedFromMg && comp.Emplacement is { } mgEmp && Exists(mgEmp) && comp.OriginalMgPos is { } mgPos)
        {
            if (now >= comp.ReturnToMgAt
                && !_director.IsPositionHazardous(mgPos, map, 1.5f)
                && _director.CountEnemiesNear(comp.Team, mgPos, map, 5.0f, now, 5f) == 0)
            {
                if ((mgPos - pos).Length() <= 2.15f)
                {
                    _transform.SetCoordinates(uid, Transform(mgEmp).Coordinates);
                    comp.Static = true;
                    comp.BailedFromMg = false;
                    comp.TacticalMode = MarineTacticalMode.Hold;
                    return null;
                }

                comp.TacticalMode = MarineTacticalMode.RemanEmplacement;
                return mgPos;
            }
        }

        // 0. If actively reloading while exposed in the open, immediately dive into nearest hard cover!
        if (IsReloading(comp, now) && (hasTarget || comp.LastKnown != null))
        {
            var threat = hasTarget ? targetPos : comp.LastKnown!.Value;
            if (EnsureCoverSolution(uid, comp, pos, threat, null, map, forceReeval: false, now))
            {
                comp.TacticalMode = MarineTacticalMode.Reload;
                comp.IsPeeking = false;
                return (comp.TacticalCoverPos!.Value - pos).Length() > 0.45f ? comp.TacticalCoverPos : null;
            }
        }

        // 0a. War Commander Bodyguards stay glued to protecting their General / Commander!
        if (comp.BodyguardOf is { } boss && Exists(boss) && _mobState.IsAlive(boss))
        {
            var bossPos = _transform.GetWorldPosition(boss);
            var distToBoss = (bossPos - pos).Length();
            comp.TacticalMode = MarineTacticalMode.EscortCommander;

            if (distToBoss > 5.0f)
            {
                ExitProne(uid, comp, now, force: true);
                comp.Running = true;
                return bossPos + PersonalOffset(uid) * 1.8f;
            }

            if (hasTarget)
                return RunPeekFireCoverLoop(uid, comp, pos, targetPos, targetDist, true, suppression, doctrine, map, bossPos, now);

            return distToBoss > 3.2f ? bossPos + PersonalOffset(uid) * 1.6f : null;
        }

        // 0a2. Physical War Commanders fight smart from hard cover behind the vanguard (relocate back if rushed!)
        if (comp.IsWarCommander && hasTarget && targetDist < 9.0f)
        {
            ExitProne(uid, comp, now, force: true);
            var away = pos - targetPos;
            var safeAnchor = pos + (away.LengthSquared() > 0.01f ? Vector2.Normalize(away) : new Vector2(0f, comp.Defender ? -1f : 1f)) * 10f;
            if (EnsureCoverSolution(uid, comp, pos, targetPos, safeAnchor, map, forceReeval: true, now, requirePeek: true))
            {
                comp.TacticalMode = MarineTacticalMode.InCover;
                return comp.TacticalCoverPos;
            }

            return safeAnchor;
        }

        // 0b. Priority Player Voice/Radio Command Execution for South Marines (Follow / Hold / Suppress / Attack)!
        if (!comp.Defender && comp.Team == "south"
            && TryHandlePlayerCommandGoal(uid, comp, squad, pos, map, hasTarget, targetPos, targetDist, suppression, doctrine, now, out var playerCmdGoal))
        {
            return playerCmdGoal;
        }

        // 1. PRIORITY FLAG CAPTURE (SOUTH) & FLAG RECAPTURE (NORTH) — runs BEFORE combat loop so NPCs ACTUALLY capture flags!
        if (!comp.IsWarCommander && comp.BodyguardOf == null && comp.TacticalRole != MarineRole.Medic
            && TryHandlePriorityFlagObjective(uid, comp, squad, pos, map, hasTarget, now, out var flagPriorityGoal))
        {
            return flagPriorityGoal;
        }

        // 3. Personal injury self-preservation: if moderately wounded with meds left, fall back behind Engineer Strongpoint or hard cover to bandage!
        if (dmgFrac >= 0.40f && comp.MedsLeft > 0 && now >= comp.NextSelfAidAt && (hasTarget || comp.LastKnown != null))
        {
            var threat = hasTarget ? targetPos : comp.LastKnown!.Value;
            if (_director.TryGetNearestStrongpoint(comp.Team, map, pos, 18f, out var aidSp)
                && _director.CountEnemiesNear(comp.Team, aidSp.BehindPos, map, 5.0f, now, 6f) == 0)
            {
                comp.TacticalMode = MarineTacticalMode.SelfAid;
                comp.IsPeeking = false;
                if ((aidSp.BehindPos - pos).Length() <= 1.25f)
                {
                    BeginSelfAid(uid, comp, now);
                    return null;
                }

                _director.TrySayTactical(uid, comp, TacticalCommsKind.FallbackToStrongpoint, aidSp.BehindPos, now);
                return aidSp.BehindPos;
            }

            if (EnsureCoverSolution(uid, comp, pos, threat, pos - (threat - pos), map, forceReeval: false, now))
            {
                comp.TacticalMode = MarineTacticalMode.SelfAid;
                comp.IsPeeking = false;
                var cover = comp.TacticalCoverPos!.Value;
                if ((cover - pos).Length() <= 0.75f)
                {
                    BeginSelfAid(uid, comp, now);
                    return null;
                }

                return cover;
            }
        }

        // 4. Active combat decision tree (either direct visual target OR squad is engaged in combat!)
        var activeThreatPos = hasTarget
            ? targetPos
            : (squad?.ThreatPos ?? (comp.LastKnown is { } lk && (now - comp.LastSeen).TotalSeconds < 7.0 ? lk : (Vector2?) null));

        if (activeThreatPos is { } threatPos)
        {
            var threatDist = (threatPos - pos).Length();

            // 4a. Squad Tactical Retreat (staged fighting withdrawal to next defense line / fallback anchor!)
            if (squad is { Order: MarineSquadOrder.TacticalRetreat } || (dmgFrac > 0.65f && comp.MedsLeft <= 0))
            {
                ExitProne(uid, comp, now, force: true);
                comp.TacticalMode = MarineTacticalMode.Retreat;
                var away = pos - threatPos;
                var fallbackDir = away.LengthSquared() > 0.01f ? Vector2.Normalize(away) : new Vector2(0f, -1f);
                Vector2 fallbackAnchor;
                if (comp.Defender && squad is { Order: MarineSquadOrder.TacticalRetreat }
                    && (squad.ObjectivePos - threatPos).Length() > threatDist - 2f)
                {
                    // North survivors pull back cohesively toward the next echelon / fallback flagpole or reactor!
                    fallbackAnchor = squad.ObjectivePos;
                }
                else if (comp.Defender && comp.Home is { } h && (h - threatPos).Length() > threatDist)
                {
                    fallbackAnchor = h;
                }
                else
                {
                    fallbackAnchor = pos + fallbackDir * 12f;
                }

                if (EnsureCoverSolution(uid, comp, pos, threatPos, fallbackAnchor, map, forceReeval: false, now))
                {
                    comp.IsPeeking = false;
                    return (comp.TacticalCoverPos!.Value - pos).Length() > 0.55f ? comp.TacticalCoverPos : null;
                }

                return fallbackAnchor;
            }

            // 4b. High Suppression: get behind hard cover immediately!
            if (suppression >= 0.48f)
            {
                if (EnsureCoverSolution(uid, comp, pos, threatPos, null, map, forceReeval: false, now))
                {
                    ExitProne(uid, comp, now, force: false);
                    comp.TacticalMode = MarineTacticalMode.InCover;
                    comp.IsPeeking = false;
                    comp.CoverHoldUntil = now + TimeSpan.FromSeconds(_random.NextFloat(1.4f, 2.6f));
                    return (comp.TacticalCoverPos!.Value - pos).Length() > 0.45f ? comp.TacticalCoverPos : null;
                }
            }

            // 4c. Coordinated Pincer Attack & Flanking Maneuver (BOTH South vs MG nests AND North counter-attacks!)
            if (squad is { Order: MarineSquadOrder.PincerAttack } && threatDist is > 5.0f and < 28f)
            {
                var isPinningElement = comp.IsBoundGroupA
                                       || comp.TacticalRole is MarineRole.Marksman or MarineRole.Medic or MarineRole.Officer;
                if (comp.TacticalRole is MarineRole.Breacher or MarineRole.Assault or MarineRole.Elite && !comp.IsBoundGroupA)
                    isPinningElement = false;

                if (isPinningElement)
                {
                    // Base-of-fire element pins/suppresses enemy from cover (and pops smoke against MG nests!)
                    comp.TacticalMode = MarineTacticalMode.BoundCover;
                    if (!hasTarget)
                    {
                        comp.SuppressPos = threatPos;
                        comp.SuppressUntil = now + TimeSpan.FromSeconds(2.2);
                    }

                    return RunPeekFireCoverLoop(uid, comp, pos, threatPos, threatDist, hasTarget, suppression, doctrine, map, preferForward: null, now);
                }

                // Flanking element swings wide 80°-100° around threat axis to hit side/rear!
                var pincerGoal = ExecuteFlankManeuver(uid, comp, squad, pos, threatPos, map, now, widePincer: true);
                if (pincerGoal != null)
                    return pincerGoal;
            }
            else if (squad != null && squad.Order is MarineSquadOrder.FlankLeft or MarineSquadOrder.FlankRight
                && comp.Flanker && comp.TacticalRole is not (MarineRole.Marksman or MarineRole.Medic or MarineRole.Officer)
                && threatDist is > 5.5f and < 24f)
            {
                var flankGoal = ExecuteFlankManeuver(uid, comp, squad, pos, threatPos, map, now, widePincer: false);
                if (flankGoal != null)
                    return flankGoal;
            }

            // 4d. Bounding Overwatch (fireteam alternates suppressing element vs advancing element!)
            if (squad is { Order: MarineSquadOrder.BoundingOverwatch } && !comp.Defender)
            {
                var isMover = comp.IsBoundGroupA == squad.BoundPhaseA;
                if (comp.TacticalRole == MarineRole.Marksman)
                    isMover = false; // Marksmen anchor overwatch
                if (comp.TacticalRole == MarineRole.Breacher && threatDist > 7f)
                    isMover = true;

                if (isMover)
                {
                    ExitProne(uid, comp, now, force: true);
                    var advanceGoal = squad.ObjectivePos;
                    if (EnsureCoverSolution(uid, comp, pos, threatPos, advanceGoal, map, forceReeval: false, now))
                    {
                        if (comp.TacticalMode != MarineTacticalMode.BoundMove)
                            _director.TrySayTactical(uid, comp, TacticalCommsKind.BoundMove, threatPos, now);

                        comp.TacticalMode = MarineTacticalMode.BoundMove;
                        comp.IsPeeking = false;
                        return (comp.TacticalCoverPos!.Value - pos).Length() > 0.55f ? comp.TacticalCoverPos : null;
                    }
                }
                else
                {
                    // Base-of-fire element: hold cover/peek and suppress enemy while buddies bound!
                    if (comp.TacticalMode != MarineTacticalMode.BoundCover)
                        _director.TrySayTactical(uid, comp, TacticalCommsKind.BoundCover, threatPos, now);

                    comp.TacticalMode = MarineTacticalMode.BoundCover;
                    return RunPeekFireCoverLoop(uid, comp, pos, threatPos, threatDist, hasTarget, suppression, doctrine, map, preferForward: null, now);
                }
            }

            // 4e. Weapon Range Management
            // Marksmen back up to cover if enemies rush inside min range!
            if (comp.TacticalRole == MarineRole.Marksman && hasTarget && targetDist < doctrine.MinRange)
            {
                ExitProne(uid, comp, now, force: true);
                var away = pos - targetPos;
                var retreatTarget = pos + (away.LengthSquared() > 0.01f ? Vector2.Normalize(away) : new Vector2(0f, 1f)) * 8f;
                if (EnsureCoverSolution(uid, comp, pos, targetPos, retreatTarget, map, forceReeval: true, now))
                {
                    comp.TacticalMode = MarineTacticalMode.InCover;
                    comp.IsPeeking = false;
                    return comp.TacticalCoverPos;
                }

                return retreatTarget;
            }

            // Close-quarters self-defense backpedal for riflemen/officers/medics if enemy rushes into melee range (<2.6m)
            if (hasTarget && targetDist < 2.6f && !doctrine.PrefersClose)
            {
                ExitProne(uid, comp, now, force: true);
                var away = pos - targetPos;
                if (away.LengthSquared() > 0.01f)
                {
                    comp.TacticalMode = MarineTacticalMode.Retreat;
                    return pos + Vector2.Normalize(away) * 3.8f;
                }
            }

            // Breachers / Shotgunners close distance aggressively from cover to cover!
            if (doctrine.PrefersClose && threatDist > doctrine.OptimalRange + 2.5f)
            {
                ExitProne(uid, comp, now, force: true);
                if (EnsureCoverSolution(uid, comp, pos, threatPos, threatPos, map, forceReeval: false, now))
                {
                    comp.TacticalMode = MarineTacticalMode.Advance;
                    if ((comp.TacticalCoverPos!.Value - pos).Length() > 0.6f)
                    {
                        comp.IsPeeking = false;
                        return comp.TacticalCoverPos;
                    }
                }
                else
                {
                    comp.TacticalMode = MarineTacticalMode.Advance;
                    return threatPos;
                }
            }

            // 4f. Standard Peek-Fire-Duck Tactical Cover Loop!
            Vector2? desiredBias;
            if (!comp.Defender)
                desiredBias = squad?.ObjectivePos;
            else if (squad != null && squad.Order is MarineSquadOrder.QrfCounterAttack or MarineSquadOrder.DefendReactor or MarineSquadOrder.ReinforceSector or MarineSquadOrder.PincerAttack)
                desiredBias = squad.ObjectivePos;
            else
                desiredBias = comp.Home;

            if (hasTarget || threatDist < 17f)
                return RunPeekFireCoverLoop(uid, comp, pos, threatPos, threatDist, hasTarget, suppression, doctrine, map, desiredBias, now);
        }

        // Out of immediate combat: stand up from prone and execute strategic objective!
        ExitProne(uid, comp, now, force: true);
        comp.IsPeeking = false;
        if (comp.TacticalMode is not (MarineTacticalMode.Ambush or MarineTacticalMode.Overwatch or MarineTacticalMode.GuardEmplacement))
        {
            comp.TacticalCoverPos = null;
            comp.TacticalPeekPos = null;
            _director.ReleaseCover(uid);
        }

        return Objective(uid, comp, squad, pos, map, now);
    }

    private bool TryHandlePlayerCommandGoal(
        EntityUid uid,
        MarineComponent comp,
        MarineSquad? squad,
        Vector2 pos,
        MapId map,
        bool hasTarget,
        Vector2 targetPos,
        float targetDist,
        float suppression,
        WeaponDoctrine doctrine,
        TimeSpan now,
        out Vector2? goal)
    {
        goal = null;

        var activeOrder = PlayerCommandKind.None;
        EntityUid? commander = null;
        var orderPos = pos;

        if (squad is { PlayerCommander: { } sqCmd } && Exists(sqCmd) && _mobState.IsAlive(sqCmd) && now < squad.PlayerOrderUntil)
        {
            activeOrder = squad.PlayerOrder;
            commander = sqCmd;
            orderPos = squad.PlayerOrderPos;
        }
        else if (comp.DirectPlayerOrder is PlayerCommandKind.Follow or PlayerCommandKind.Hold or PlayerCommandKind.Attack or PlayerCommandKind.Suppress
                 && now < comp.DirectOrderUntil
                 && comp.PlayerOrderIssuer is { } issuer && Exists(issuer) && _mobState.IsAlive(issuer))
        {
            activeOrder = comp.DirectPlayerOrder;
            commander = issuer;
            orderPos = comp.DirectOrderPos;
        }

        if (activeOrder == PlayerCommandKind.None || commander is not { } cmdUid)
            return false;

        if (activeOrder == PlayerCommandKind.Follow)
        {
            var playerPos = _transform.GetWorldPosition(cmdUid);
            var distToPlayer = (playerPos - pos).Length();
            comp.TacticalMode = MarineTacticalMode.FollowPlayer;

            // If suppressed right next to player, briefly duck into cover while staying close!
            if (hasTarget && suppression >= 0.45f && distToPlayer < 10f)
            {
                goal = RunPeekFireCoverLoop(uid, comp, pos, targetPos, targetDist, true, suppression, doctrine, map, playerPos, now);
                return true;
            }

            if (distToPlayer > 3.8f)
            {
                ExitProne(uid, comp, now, force: true);
                comp.Running = distToPlayer > 5.2f;
                goal = playerPos + PersonalOffset(uid) * 1.9f;
                return true;
            }

            // Hold guard next to player, taking nearby cover if fighting!
            if (hasTarget)
            {
                goal = RunPeekFireCoverLoop(uid, comp, pos, targetPos, targetDist, true, suppression, doctrine, map, playerPos, now);
                return true;
            }

            comp.Running = false;
            return true;
        }

        if (activeOrder == PlayerCommandKind.Hold)
        {
            comp.TacticalMode = MarineTacticalMode.PlayerHold;
            var distToHold = (orderPos - pos).Length();

            if (hasTarget)
            {
                goal = RunPeekFireCoverLoop(uid, comp, pos, targetPos, targetDist, true, suppression, doctrine, map, orderPos, now);
                return true;
            }

            if (distToHold > 6.0f)
            {
                goal = orderPos + PersonalOffset(uid) * 2.2f;
                return true;
            }

            // Snap to hard cover around hold point looking outward!
            var lookOutPos = orderPos + (comp.DirectOrderDir != Vector2.Zero ? comp.DirectOrderDir : new Vector2(0f, -1f)) * 12f;
            if (EnsureCoverSolution(uid, comp, pos, lookOutPos, orderPos, map, forceReeval: false, now))
            {
                var cp = comp.TacticalCoverPos!.Value;
                if ((cp - orderPos).Length() <= 7.5f && (cp - pos).Length() > 0.55f)
                {
                    goal = cp;
                    return true;
                }
            }

            return true;
        }

        if (activeOrder == PlayerCommandKind.Suppress)
        {
            comp.TacticalMode = MarineTacticalMode.Suppress;
            comp.SuppressPos = orderPos;
            comp.SuppressUntil = now + TimeSpan.FromSeconds(2.0);
            if (EnsureCoverSolution(uid, comp, pos, orderPos, pos, map, forceReeval: false, now, requirePeek: true))
            {
                goal = RunPeekFireCoverLoop(uid, comp, pos, orderPos, (orderPos - pos).Length(), hasTarget, suppression, doctrine, map, pos, now);
                return true;
            }

            return true;
        }

        if (activeOrder == PlayerCommandKind.Attack)
        {
            comp.TacticalMode = MarineTacticalMode.PlayerAttack;
            if (hasTarget)
            {
                goal = RunPeekFireCoverLoop(uid, comp, pos, targetPos, targetDist, true, suppression, doctrine, map, orderPos, now);
                return true;
            }

            if ((orderPos - pos).Length() > 4.0f)
            {
                ExitProne(uid, comp, now, force: true);
                goal = orderPos + PersonalOffset(uid) * 1.8f;
                return true;
            }

            return false; // Reached attack target — let standard combat/objective seamlessly take over!
        }

        return false;
    }

    // =========================================================================
    // MULTI-THREAT COVER + PEEK-POINT PAIR SOLVER & PEEK-FIRE-DUCK LOOP
    // =========================================================================

    private Vector2? RunPeekFireCoverLoop(
        EntityUid uid,
        MarineComponent comp,
        Vector2 pos,
        Vector2 threatPos,
        float threatDist,
        bool hasTarget,
        float suppression,
        WeaponDoctrine doctrine,
        MapId map,
        Vector2? preferForward,
        TimeSpan now)
    {
        if (!EnsureCoverSolution(uid, comp, pos, threatPos, preferForward, map, forceReeval: false, now))
        {
            // No solid hard cover within 12.5m: NEVER stand frozen like a mannequin in an open street!
            if (hasTarget)
                return ComputeOpenStreetCombatMove(uid, comp, pos, threatPos, threatDist, suppression, doctrine, map, preferForward, now);

            return threatPos;
        }

        var coverPos = comp.TacticalCoverPos!.Value;
        var peekPos = comp.TacticalPeekPos ?? coverPos;
        var distToCover = (coverPos - pos).Length();
        var distToPeek = (peekPos - pos).Length();

        if (comp.IsPeeking)
        {
            // Duck back into cover if: burst finished / peek timer expired / suppressed / reloading / damaged!
            var shouldDuck = now >= comp.PeekUntil
                             || suppression >= 0.48f
                             || IsReloading(comp, now)
                             || (now - comp.LastDamaged).TotalSeconds < 0.75;

            if (shouldDuck)
            {
                comp.IsPeeking = false;
                comp.TacticalMode = MarineTacticalMode.InCover;
                comp.CoverHoldUntil = now + TimeSpan.FromSeconds(_random.NextFloat(1.2f, 2.2f) + suppression * 1.1f);
                comp.Running = suppression > 0.45f;
                return distToCover > 0.45f ? coverPos : null;
            }

            comp.TacticalMode = MarineTacticalMode.PeekFire;
            if (distToPeek > 0.45f)
            {
                ExitProne(uid, comp, now, force: true);
                comp.Running = false; // Deliberate step-out peek instead of frantic sprinting!
                return peekPos;
            }

            return null;
        }

        // Currently moving to or holding inside CoverPos
        if (distToCover > 0.55f)
        {
            ExitProne(uid, comp, now, force: true);
            comp.TacticalMode = MarineTacticalMode.InCover;
            comp.Running = distToCover > 2.6f || suppression > 0.30f;
            return coverPos;
        }

        // Arrived safely behind hard cover! Hold position deliberately, then peek out to deliver braced fire!
        if (now >= comp.CoverHoldUntil && suppression < 0.48f && !IsReloading(comp, now))
        {
            if (comp.CoverHasPeek)
            {
                comp.NoPeekFailCount = 0;
                comp.IsPeeking = true;
                comp.TacticalMode = MarineTacticalMode.PeekFire;
                comp.PeekUntil = now + TimeSpan.FromSeconds(_random.NextFloat(2.0f, 3.2f));
                comp.AimReadyAt = now + TimeSpan.FromSeconds(0.28f);
                ExitProne(uid, comp, now, force: true);
                comp.Running = false;
                return peekPos;
            }

            // FIX BUG 2: Never sit permanently trapped behind blind cover with CoverHasPeek == false!
            // Immediately search for peeking cover or pivot laterally around the obstacle to establish a firing line!
            comp.NoPeekFailCount++;
            comp.TacticalCoverPos = null;
            comp.TacticalPeekPos = null;
            comp.NextCoverEval = TimeSpan.Zero;
            _director.ReleaseCover(uid);

            if (comp.NoPeekFailCount <= 2 && EnsureCoverSolution(uid, comp, pos, threatPos, preferForward ?? threatPos, map, forceReeval: true, now, requirePeek: true))
            {
                comp.TacticalMode = MarineTacticalMode.InCover;
                return comp.TacticalCoverPos;
            }

            comp.NoPeekFailCount = 0;
            var toThreat = threatPos - pos;
            var len = toThreat.Length();
            if (len > 0.5f)
            {
                var fwd = toThreat / len;
                var side = new Vector2(-fwd.Y, fwd.X) * (_random.Prob(0.5f) ? 1f : -1f);
                comp.TacticalMode = MarineTacticalMode.Flank;
                return pos + side * 4.5f + fwd * 2.2f;
            }
        }

        comp.TacticalMode = MarineTacticalMode.InCover;
        return null;
    }

    private Vector2? ComputeOpenStreetCombatMove(
        EntityUid uid,
        MarineComponent comp,
        Vector2 pos,
        Vector2 threatPos,
        float threatDist,
        float suppression,
        WeaponDoctrine doctrine,
        MapId map,
        Vector2? preferForward,
        TimeSpan now)
    {
        // 1. If a friendly Combat Engineer Strongpoint (sandbags!) is nearby, sprint straight behind those sandbags!
        if (_director.TryGetNearestStrongpoint(comp.Team, map, pos, 14f, out var sp)
            && (sp.BehindPos - pos).Length() > 1.3f
            && (sp.BehindPos - threatPos).Length() >= 3.2f)
        {
            ExitProne(uid, comp, now, force: true);
            comp.TacticalMode = MarineTacticalMode.InCover;
            comp.Running = true;
            return sp.BehindPos;
        }

        // 2. Advance cleanly into human-scale effective weapon range if target is out of range
        if (threatDist > doctrine.MaxRange - 0.5f && !comp.Defender)
        {
            ExitProne(uid, comp, now, force: true);
            comp.TacticalMode = MarineTacticalMode.Advance;
            comp.Running = threatDist > doctrine.MaxRange + 2.5f;
            return threatPos;
        }

        // 3. POSITIONAL WARFARE (NO frantic circle-strafing!): drop prone / plant feet & hold firing stance!
        if (suppression > 0.30f || doctrine.PrefersProne || threatDist >= 5.5f)
        {
            comp.TacticalMode = MarineTacticalMode.Hold;
            comp.Running = false;
            comp.AimHoldStill = true;
            if (suppression > 0.35f || doctrine.PrefersProne)
                EnterProne(uid, comp, now, _random.NextFloat(2.4f, 4.2f));
            return null;
        }

        // Close-quarters steady firing stance (step deliberately, never run wildly back and forth!)
        comp.TacticalMode = MarineTacticalMode.Hold;
        comp.Running = false;
        comp.AimHoldStill = true;
        return null;
    }

    private bool EnsureCoverSolution(
        EntityUid uid,
        MarineComponent comp,
        Vector2 pos,
        Vector2 threatPos,
        Vector2? progressGoal,
        MapId map,
        bool forceReeval,
        TimeSpan now,
        bool requirePeek = false)
    {
        // Validate existing cover: still blocks threat, not hazardous, threat hasn't flanked around it!
        if (!forceReeval && comp.TacticalCoverPos is { } existing && now < comp.NextCoverEval
            && (!requirePeek || comp.CoverHasPeek))
        {
            var distToExisting = (existing - pos).Length();
            var stillProtected = !HasLineOfSightToPoint(uid, map, threatPos, existing);
            var safeFromHazards = !_director.IsPositionHazardous(existing, map, 0.5f);
            var threatShifted = comp.CoverThreatPos is { } prevThreat && (prevThreat - threatPos).LengthSquared() > 25f;

            if (distToExisting < 13f && stillProtected && safeFromHazards && !threatShifted)
                return true;
        }

        if (!forceReeval && !_director.TryConsumeCoverBudget(now))
            return comp.TacticalCoverPos != null;

        comp.NextCoverEval = now + TimeSpan.FromSeconds(_random.NextFloat(5.5f, 8.5f));

        if (!TryFindTacticalCover(uid, comp, pos, threatPos, progressGoal, map, now, out var solution, requirePeek))
        {
            comp.TacticalCoverPos = null;
            comp.TacticalPeekPos = null;
            comp.CoverHasPeek = false;
            _director.ReleaseCover(uid);
            return false;
        }

        comp.TacticalCoverPos = solution.CoverPos;
        comp.TacticalPeekPos = solution.PeekPos;
        comp.CoverThreatPos = threatPos;
        comp.CoverHasPeek = solution.HasPeek;
        _director.ReserveCover(uid, map, solution.CoverPos, now + TimeSpan.FromSeconds(8.0));
        return true;
    }

    private bool TryFindTacticalCover(
        EntityUid uid,
        MarineComponent comp,
        Vector2 pos,
        Vector2 threatPos,
        Vector2? progressGoal,
        MapId map,
        TimeSpan now,
        out CoverSolution best,
        bool requirePeek = false)
    {
        best = default;
        var bestScore = float.MinValue;
        var found = false;

        var doctrine = GetDoctrine(comp);
        var searchRadius = MathF.Max(comp.CoverSearchRadius, 10.0f);
        var jitter = _random.NextFloat(0f, 36f);

        // Gather up to 2 secondary known enemy positions so cover doesn't expose our back!
        var secondaryThreats = new List<Vector2>(2);
        foreach (var contact in _director.GetTeamContacts(comp.Team, map, now, 8f))
        {
            if ((contact.Position - threatPos).LengthSquared() < 9f)
                continue;
            if ((contact.Position - pos).LengthSquared() > 22f * 22f)
                continue;

            secondaryThreats.Add(contact.Position);
            if (secondaryThreats.Count >= 2)
                break;
        }

        var goalDistNow = progressGoal is { } pg ? (pg - pos).Length() : 0f;

        // 0. PRIORITY CHECK: Friendly Combat Engineer Field Strongpoint (sandbag firing line!) gets a huge +22 tactical bonus!
        if (_director.TryGetNearestStrongpoint(comp.Team, map, pos, 14f, out var sp))
        {
            var side = new Vector2(-sp.FacingDir.Y, sp.FacingDir.X);
            var spSlots = new[] { sp.BehindPos, sp.BehindPos + side * 1.15f, sp.BehindPos - side * 1.15f };
            for (var si = 0; si < spSlots.Length; si++)
            {
                var slot = spSlots[si];
                if (_director.IsPositionHazardous(slot, map, 1.0f) || _director.IsCoverReservedByOther(uid, map, slot, now))
                    continue;

                var td = (slot - threatPos).Length();
                if (td < 3.0f || td > doctrine.MaxRange + 4.5f)
                    continue;

                // Ensure the sandbags actually sit roughly between slot and threat (dot > 0.15)
                var toThreatFromSp = Vector2.Normalize(threatPos - sp.Center);
                if (Vector2.Dot(toThreatFromSp, sp.FacingDir) < 0.15f)
                    continue;

                var slotDist = (slot - pos).Length();
                var hasSpPeek = HasLineOfSightToPoint(uid, map, slot, threatPos)
                                || TryFindAdjacentPeekTile(uid, slot, threatPos, map, out _);
                if (requirePeek && !hasSpPeek)
                    continue;

                var spScore = 44f - slotDist * 1.1f - MathF.Abs(td - doctrine.OptimalRange) * 0.45f;
                if (spScore > bestScore)
                {
                    bestScore = spScore;
                    best = new CoverSolution
                    {
                        CoverPos = slot,
                        PeekPos = slot, // Fire right OVER the climbable sandbags with Cover Bracing!
                        ThreatPos = threatPos,
                        Score = spScore,
                        HasPeek = true,
                        IsIndoor = false,
                    };
                    found = true;
                }
            }
        }

        // 10 angles x 4 radii = ~40 rays max (60% less CPU than 16x6 while finding great indoor/peek cover!)
        for (var i = 0; i < 10; i++)
        {
            var dir = Angle.FromDegrees(i * 36f + jitter).ToWorldVec();

            for (var r = 1.8f; r <= searchRadius; r += 2.4f)
            {
                var candidate = pos + dir * r;

                // Must be reachable without walking straight through a solid wall on this ray
                if (Cast(null, map, pos, dir, r, BlockMask, uid, out _, out _))
                    break;

                // Reject hazardous positions (grenades / mortars / rockets / ACV-30 / reactor meltdown)
                if (_director.IsPositionHazardous(candidate, map, 1.0f))
                    continue;

                // Avoid stacking on an ally's reserved cover spot
                if (_director.IsCoverReservedByOther(uid, map, candidate, now))
                    continue;

                var toCandidate = candidate - threatPos;
                var threatDist = toCandidate.Length();
                if (threatDist < 2.8f || threatDist > doctrine.MaxRange + 6f)
                    continue;

                // Must actually have HARD bullet-blocking cover immediately in front of candidate!
                if (!Cast(null, map, threatPos, toCandidate / threatDist, threatDist, ShotMask, uid, out var hitDist, out var hit))
                    continue;

                if (HasComp<MobStateComponent>(hit))
                    continue;

                // Cover obstacle must sit tightly in front of the candidate (0.28m..2.3m away)
                var coverMargin = threatDist - hitDist;
                if (coverMargin < 0.28f || coverMargin > 2.3f)
                    continue;

                // Check for a clean adjacent Peek Tile (corner / doorway pie-ing!)
                var hasPeek = TryFindAdjacentPeekTile(uid, candidate, threatPos, map, out var peekPos);
                if (requirePeek && !hasPeek)
                    continue;

                var isIndoor = IsRoofedAt(map, candidate);

                // Score this cover candidate!
                var score = 20f;

                // Prefer close cover so we don't sprint across open fire for 10 tiles
                score -= r * 1.35f;

                // Prefer optimal weapon range band
                score -= MathF.Abs(threatDist - doctrine.OptimalRange) * 0.50f;

                // Reward progress toward objective / retreat direction
                if (progressGoal is { } goal)
                {
                    var progress = goalDistNow - (goal - candidate).Length();
                    score += progress * 1.25f;
                }

                // Strongly reward indoor/building/doorway cover for North defenders & ambushing troops!
                if (isIndoor)
                    score += comp.Defender ? 7.5f : 3.5f;

                // Penalize exposure to secondary enemies
                for (var s = 0; s < secondaryThreats.Count; s++)
                {
                    if (HasLineOfSightToPoint(uid, map, secondaryThreats[s], candidate))
                        score -= 7.5f;
                }

                if (hasPeek)
                    score += 11.0f;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = new CoverSolution
                    {
                        CoverPos = candidate,
                        PeekPos = hasPeek ? peekPos : candidate,
                        ThreatPos = threatPos,
                        Score = score,
                        HasPeek = hasPeek,
                        IsIndoor = isIndoor,
                    };
                    found = true;
                }

                break; // Found a valid cover spot along this ray; try next angle
            }
        }

        return found;
    }

    private bool TryFindAdjacentPeekTile(EntityUid uid, Vector2 coverPos, Vector2 threatPos, MapId map, out Vector2 peekPos)
    {
        peekPos = coverPos;
        var toThreat = threatPos - coverPos;
        var len = toThreat.Length();
        if (len < 0.5f)
            return false;

        var fwd = toThreat / len;
        var side = new Vector2(-fwd.Y, fwd.X);

        // Test left corner, right corner, and slight forward-diagonal steps around the obstacle
        var offsets = new[]
        {
            side * 1.25f,
            -side * 1.25f,
            side * 1.4f + fwd * 0.55f,
            -side * 1.4f + fwd * 0.55f,
        };

        for (var i = 0; i < offsets.Length; i++)
        {
            var cand = coverPos + offsets[i];
            var step = cand - coverPos;
            var stepLen = step.Length();

            // Must be walkable from coverPos
            if (Cast(null, map, coverPos, step / stepLen, stepLen, BlockMask, uid, out _, out _))
                continue;

            // Must NOT be hazardous
            if (_director.IsPositionHazardous(cand, map, 0.5f))
                continue;

            // Must have clean line-of-fire to the threat!
            if (HasLineOfSightToPoint(uid, map, cand, threatPos))
            {
                peekPos = cand;
                return true;
            }
        }

        return false;
    }

    // =========================================================================
    // COORDINATED FLANKING MANEUVER
    // =========================================================================

    private Vector2? ExecuteFlankManeuver(
        EntityUid uid,
        MarineComponent comp,
        MarineSquad squad,
        Vector2 pos,
        Vector2 threatPos,
        MapId map,
        TimeSpan now,
        bool widePincer = false)
    {
        if (comp.FlankPoint is { } existing && now < comp.FlankUntil)
        {
            if ((existing - pos).Length() > 2.4f)
            {
                ExitProne(uid, comp, now, force: true);
                comp.TacticalMode = widePincer ? MarineTacticalMode.PincerFlank : MarineTacticalMode.Flank;
                comp.IsPeeking = false;
                return existing;
            }

            // Reached flanking position! Engage from flank cover!
            comp.FlankPoint = null;
            return null;
        }

        // Compute a walkable flanking arc 75°–100° around the threat
        var toThreat = threatPos - pos;
        var dist = toThreat.Length();
        if (dist < 4.5f)
            return null;

        var fwd = toThreat / dist;
        var sideSign = squad.Order == MarineSquadOrder.FlankLeft
            ? 1f
            : squad.Order == MarineSquadOrder.FlankRight
                ? -1f
                : (squad.FlankSide != 0 ? squad.FlankSide : 1f);
        var side = new Vector2(-fwd.Y, fwd.X) * sideSign;

        var flankDist = widePincer ? Math.Clamp(dist * 0.80f, 7.5f, 14.5f) : Math.Clamp(dist * 0.65f, 6.5f, 12f);
        var fwdPush = widePincer ? MathF.Min(dist * 0.60f, 7.0f) : MathF.Min(dist * 0.45f, 5.5f);
        var candidate = pos + side * flankDist + fwd * fwdPush;

        // If first flank side is immediately blocked by wall, try opposite flank
        var toCand = candidate - pos;
        if (Cast(null, map, pos, Vector2.Normalize(toCand), MathF.Min(toCand.Length(), 4f), BlockMask, uid, out _, out _))
        {
            candidate = pos - side * flankDist + fwd * fwdPush;
        }

        comp.FlankPoint = candidate;
        comp.FlankUntil = now + TimeSpan.FromSeconds(13f);
        comp.TacticalMode = widePincer ? MarineTacticalMode.PincerFlank : MarineTacticalMode.Flank;
        comp.IsPeeking = false;
        ExitProne(uid, comp, now, force: true);
        _director.TrySayTactical(uid, comp, widePincer ? TacticalCommsKind.PincerMove : TacticalCommsKind.Flanking, threatPos, now);
        return candidate;
    }

    // =========================================================================
    // FIELD SELF-AID & COMBAT MEDIC / BUDDY RESCUE
    // =========================================================================

    private void BeginSelfAid(EntityUid uid, MarineComponent comp, TimeSpan now)
    {
        if (comp.SelfAidUntil != TimeSpan.Zero || comp.MedsLeft <= 0)
            return;

        comp.SelfAidUntil = now + TimeSpan.FromSeconds(2.6f);
        comp.TacticalMode = MarineTacticalMode.SelfAid;
        _audio.PlayPvs(BandageStartSound, uid, AudioParams.Default.WithVolume(-2f));
        _popup.PopupEntity(Loc.GetString("marine-self-aid"), uid, PopupType.Small);
        _director.TrySayTactical(uid, comp, TacticalCommsKind.WoundedSelf, null, now);
    }

    private bool UpdateSelfAid(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, float dmgFrac, float suppression, TimeSpan now)
    {
        if (comp.SelfAidUntil == TimeSpan.Zero)
            return false;

        // Abort bandaging if enemy rushes right into our face (<3.2 tiles) with LOS
        if (comp.Target is { } t && Exists(t) && (_transform.GetWorldPosition(t) - pos).Length() < 3.2f)
        {
            comp.SelfAidUntil = TimeSpan.Zero;
            return false;
        }

        comp.MoveDir = Vector2.Zero;
        comp.TacticalMode = MarineTacticalMode.SelfAid;

        if (now < comp.SelfAidUntil)
            return true;

        comp.SelfAidUntil = TimeSpan.Zero;
        comp.MedsLeft = Math.Max(0, comp.MedsLeft - 1);
        comp.NextSelfAidAt = now + TimeSpan.FromSeconds(14f);

        ApplyFieldTreatment(uid, healAmount: 24f);
        _audio.PlayPvs(BandageDoneSound, uid, AudioParams.Default.WithVolume(-2f));
        return false;
    }

    private bool UpdateMedicRescue(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, float suppression, TimeSpan now)
    {
        var isExplicitPlayerCall = comp.RescueTarget is { } rt
                                   && comp.DirectPlayerOrder == PlayerCommandKind.Medic
                                   && comp.PlayerOrderIssuer == rt
                                   && now < comp.DirectOrderUntil;

        // Only Medics actively hunt across 32m for wounded players (16m for bots); regular riflemen help critical players/comrades nearby!
        var isMedic = comp.TacticalRole == MarineRole.Medic;
        if (!isMedic && !isExplicitPlayerCall && !comp.DraggingPatient
            && (comp.Target != null || suppression > 0.35f))
        {
            return false;
        }

        // Finite medical supplies! Even with 0 meds left, a Medic can STILL drag a CRITICAL player out of fire into cover once.
        var hasMeds = comp.MedsLeft > 0;

        // Validate existing rescue target
        if (comp.RescueTarget is { } patient)
        {
            var isPlayerPatient = HasComp<ActorComponent>(patient);
            var patientCrit = _mobState.IsCritical(patient);
            var needsCare = isExplicitPlayerCall
                ? (patientCrit || DamageFraction(patient) >= 0.05f)
                : (isPlayerPatient ? (patientCrit || DamageFraction(patient) >= 0.22f) : NeedsFieldCare(patient));

            var canHelpWithoutMeds = !hasMeds && isPlayerPatient && patientCrit && (comp.DraggingPatient || (now - comp.DragStartedAt).TotalSeconds > 12.0);

            if (!Exists(patient) || _mobState.IsDead(patient) || !needsCare || (!hasMeds && !canHelpWithoutMeds))
            {
                StopBuddyDrag(uid, comp);
                comp.RescueTarget = null;
                comp.RescueHealUntil = TimeSpan.Zero;
                if (isExplicitPlayerCall)
                    comp.DirectPlayerOrder = PlayerCommandKind.None;
            }
        }

        // Scan for wounded / critical allies (STRICT PRIORITY FOR LIVE PLAYERS!)
        if (comp.RescueTarget == null && now >= comp.NextRescueScan)
        {
            comp.NextRescueScan = now + TimeSpan.FromSeconds(isMedic ? 1.4f : 3.2f);
            var searchRadius = isMedic ? 32f : 12f;
            var coords = new MapCoordinates(pos, map);

            EntityUid? bestPatient = null;
            var bestScore = float.MaxValue;

            foreach (var (ally, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, searchRadius, LookupFlags.Dynamic | LookupFlags.Uncontained))
            {
                if (ally == uid || _mobState.IsDead(ally) || !IsFriendly(comp, ally))
                    continue;

                var isPlayer = HasComp<ActorComponent>(ally);
                var isCrit = _mobState.IsCritical(ally);

                // With 0 meds left, only rescue critical players by dragging them to cover!
                if (!hasMeds && !(isMedic && isPlayer && isCrit))
                    continue;

                // Regular riflemen only leave combat for critical players or very close critical bots
                var allyPos = _transform.GetWorldPosition(ally);
                var d = (allyPos - pos).Length();
                if (!isPlayer && d > (isMedic ? 16f : 7.0f))
                    continue;

                var needsHelp = isPlayer ? (isCrit || DamageFraction(ally) >= 0.22f) : NeedsFieldCare(ally);
                if (!needsHelp)
                    continue;

                if (_director.IsPositionHazardous(allyPos, map, 1.0f))
                    continue;

                // MASSIVE PLAYER PRIORITY: critical player (-45) > wounded player (-22) > critical bot (-8) > wounded bot
                var score = d;
                if (isPlayer && isCrit)
                    score -= 45f;
                else if (isPlayer)
                    score -= 22f;
                else if (isCrit)
                    score -= 8f;

                if (score < bestScore)
                {
                    bestScore = score;
                    bestPatient = ally;
                }
            }

            if (bestPatient != null)
            {
                comp.RescueTarget = bestPatient;
                comp.RescueHealUntil = TimeSpan.Zero;
                _director.TrySayTactical(uid, comp, TacticalCommsKind.MedicComing, _transform.GetWorldPosition(bestPatient.Value), now);
            }
        }

        if (comp.RescueTarget is not { } targetPatient)
            return false;

        var patientPos = _transform.GetWorldPosition(targetPatient);
        var dist = (patientPos - pos).Length();
        comp.TacticalMode = comp.DraggingPatient ? MarineTacticalMode.MedicDrag : MarineTacticalMode.MedicRescue;

        // ACTIVE BUDDY DRAG: pulling a critical player/comrade BACKWARD behind cover before injecting!
        if (comp.DraggingPatient)
        {
            var stillPulling = TryComp<PullerComponent>(uid, out var puller) && puller.Pulling == targetPatient;
            var timedOut = (now - comp.DragStartedAt).TotalSeconds >= 6.5;
            var closeEnemy = comp.Target is { } ct && Exists(ct) && (_transform.GetWorldPosition(ct) - pos).Length() < 3.5f;
            var arrived = comp.DragSafeDest is not { } safeDest || (safeDest - pos).Length() <= 1.3f;

            if (!stillPulling || timedOut || closeEnemy || arrived)
            {
                StopBuddyDrag(uid, comp);
                if (!hasMeds)
                {
                    _director.TrySayTactical(uid, comp, TacticalCommsKind.MedicEmpty, patientPos, now, urgent: true);
                    comp.RescueTarget = null;
                    return false;
                }
            }
            else
            {
                ExitProne(uid, comp, now, force: true);
                comp.Running = false;
                ApplyTacticalNavigation(uid, comp, pos, comp.DragSafeDest!.Value, false, Vector2.Zero, map, now);
                UpdateFacing(uid, comp, pos, false, Vector2.Zero, now);
                CheckStuckAndOscillation(uid, comp, pos, map, now);
                return true;
            }
        }

        // Arrived next to CRITICAL player/comrade under threat -> DRAG THEM BACK BEHIND COVER FIRST (NO SMOKE, WITH WINGMAN COVER!)
        if (dist > 1.75f)
        {
            ExitProne(uid, comp, now, force: true);
            comp.Running = true;
            ApplyTacticalNavigation(uid, comp, pos, patientPos, false, Vector2.Zero, map, now);
            UpdateFacing(uid, comp, pos, false, Vector2.Zero, now);
            CheckStuckAndOscillation(uid, comp, pos, map, now);
            return true;
        }

        if (comp.RescueHealUntil == TimeSpan.Zero && _mobState.IsCritical(targetPatient)
            && (now - comp.DragStartedAt).TotalSeconds > 10.0)
        {
            var nearEnemy = _director.GetNearestContact(comp.Team, patientPos, map, 26f, 10f, now);
            if (nearEnemy != null)
            {
                var away = patientPos - nearEnemy.Position;
                var backDir = away.LengthSquared() > 0.01f
                    ? Vector2.Normalize(away)
                    : new Vector2(0f, comp.Team == "south" ? 1f : -1f);
                var retreatBias = patientPos + backDir * 8.0f;

                Vector2? safeDest = null;
                // PRIORITY #1: Drag critical player/soldier straight behind the nearest Combat Engineer Field Strongpoint (Aid Post)!
                if (_director.TryGetNearestStrongpoint(comp.Team, map, patientPos, 20f, out var aidPost)
                    && _director.CountEnemiesNear(comp.Team, aidPost.BehindPos, map, 5.5f, now, 6f) == 0
                    && !_director.IsPositionHazardous(aidPost.BehindPos, map, 1.0f))
                {
                    safeDest = aidPost.BehindPos;
                }
                else if (TryFindTacticalCover(uid, comp, patientPos, nearEnemy.Position, retreatBias, map, now, out var dragCover)
                    && (dragCover.CoverPos - patientPos).Length() is >= 1.5f and <= 11.5f)
                {
                    safeDest = dragCover.CoverPos;
                }
                else if (HasLineOfSightToPoint(uid, map, nearEnemy.Position, patientPos))
                {
                    // Even if no hard wall within 10m, drag player 6.5m backward away from enemy fire!
                    safeDest = patientPos + backDir * 6.5f;
                }

                if (safeDest is { } dest && _pulling.TryStartPull(uid, targetPatient))
                {
                    comp.DraggingPatient = true;
                    comp.DragSafeDest = dest;
                    comp.DragStartedAt = now;
                    comp.TacticalMode = MarineTacticalMode.MedicDrag;
                    _director.TrySayTactical(uid, comp, TacticalCommsKind.MedicDragStart, dest, now, urgent: true);

                    // Assign nearest free allied soldier as Wingman to lay suppressing fire while Medic drags player to cover!
                    if (HasComp<ActorComponent>(targetPatient))
                        CallWingmanCover(uid, comp, pos, nearEnemy.Position, map, now);

                    return true;
                }
            }
        }

        if (!hasMeds)
        {
            _director.TrySayTactical(uid, comp, TacticalCommsKind.MedicEmpty, patientPos, now, urgent: true);
            comp.RescueTarget = null;
            return false;
        }

        // Next to wounded comrade/player: administer finite emergency combat medipen & bandage!
        comp.MoveDir = Vector2.Zero;
        FacePoint(uid, patientPos);

        if (comp.RescueHealUntil == TimeSpan.Zero)
        {
            comp.RescueHealUntil = now + TimeSpan.FromSeconds(isMedic ? 1.6f : 2.3f);
            _audio.PlayPvs(isMedic ? InjectorSound : BandageStartSound, targetPatient, AudioParams.Default.WithVolume(-2f));
            _popup.PopupEntity(Loc.GetString("marine-medic-treating"), targetPatient, PopupType.Small);
            return true;
        }

        if (now < comp.RescueHealUntil)
            return true;

        comp.RescueHealUntil = TimeSpan.Zero;
        comp.MedsLeft = Math.Max(0, comp.MedsLeft - 1);
        ApplyFieldTreatment(targetPatient, healAmount: isMedic ? 46f : 28f);
        _audio.PlayPvs(BandageDoneSound, targetPatient, AudioParams.Default.WithVolume(-2f));
        _director.TrySayTactical(uid, comp, comp.MedsLeft == 0 ? TacticalCommsKind.MedicEmpty : TacticalCommsKind.MedicDone, patientPos, now);
        comp.RescueTarget = null;
        if (isExplicitPlayerCall)
            comp.DirectPlayerOrder = PlayerCommandKind.None;
        return false;
    }

    private void CallWingmanCover(EntityUid medicUid, MarineComponent medicComp, Vector2 pos, Vector2 threatPos, MapId map, TimeSpan now)
    {
        var coords = new MapCoordinates(pos, map);
        foreach (var (ally, allyComp) in _lookup.GetEntitiesInRange<MarineComponent>(coords, 14f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (ally == medicUid || HasComp<ActorComponent>(ally) || allyComp.Passive || allyComp.Team != medicComp.Team
                || !_mobState.IsAlive(ally) || allyComp.TacticalRole == MarineRole.Medic || allyComp.TacticalMode == MarineTacticalMode.Raise)
            {
                continue;
            }

            allyComp.SuppressPos = threatPos;
            allyComp.SuppressUntil = now + TimeSpan.FromSeconds(5.5);
            allyComp.Alertness = 1f;
            _director.TrySayTactical(ally, allyComp, TacticalCommsKind.WingmanCover, threatPos, now, urgent: true);
            break;
        }
    }

    // =========================================================================
    // COMBAT ENGINEER FIELD STRONGPOINT & CASUALTY AID POST BUILDER
    // =========================================================================

    private bool UpdateEngineerFortification(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, float suppression, TimeSpan now)
    {
        if (comp.TacticalRole != MarineRole.Engineer || comp.Static || comp.Passive)
            return false;

        // A. Finish active sandbag strongpoint construction
        if (comp.EngineerBuildFinishAt is { } finishAt && comp.EngineerBuildPos is { } buildCenter)
        {
            // Abort if enemy rushes point-blank (<4m)
            if (comp.Target is { } bt && Exists(bt) && (_transform.GetWorldPosition(bt) - pos).Length() < 4.0f)
            {
                comp.EngineerBuildFinishAt = null;
                comp.EngineerBuildPos = null;
                return false;
            }

            comp.MoveDir = Vector2.Zero;
            comp.TacticalMode = MarineTacticalMode.BuildStrongpoint;
            FacePoint(uid, buildCenter + comp.EngineerBuildDir * 3f);

            if (now < finishAt)
                return true;

            comp.EngineerBuildFinishAt = null;
            comp.EngineerBuildPos = null;
            comp.NextEngineerBuild = now + TimeSpan.FromSeconds(52f);

            ConstructFieldStrongpoint(uid, comp, buildCenter, comp.EngineerBuildDir, map, now);
            return false;
        }

        // B. Decide when to deploy a fresh 3-tile crescent sandbag strongpoint + field aid post!
        if (now < comp.NextEngineerBuild || suppression > 0.65f)
            return false;

        if (_director.HasFriendlyStrongpointNear(comp.Team, map, pos, 15.5f))
            return false;

        // Only build when fighting / near a frontline threat (6..20m away) OR EngineerSupport squad arrived at its fortification junction!
        var squad = _director.GetSquad(comp.SquadId);
        var threatPos = comp.Target is { } t && Exists(t)
            ? _transform.GetWorldPosition(t)
            : (squad?.ThreatPos ?? (comp.LastKnown is { } lk && (now - comp.LastSeen).TotalSeconds < 12.0 ? lk : (Vector2?) null));

        Vector2 dir;
        if (threatPos is { } threat)
        {
            var toThreat = threat - pos;
            var dist = toThreat.Length();
            if (dist < 5.5f || dist > 20f)
                return false;

            dir = toThreat / dist;
        }
        else if (squad is { Order: MarineSquadOrder.HoldStrongpoint }
                 && (squad.ObjectivePos - pos).Length() <= 7.5f
                 && !_director.IsInsideSouthBase(pos))
        {
            // Prepared engineering fortification at assigned crossroads facing enemy approach!
            var aimWorld = _director.LocalToWorld(comp.Team == "south" ? new Vector2(-85f, -52f) : new Vector2(-85f, 74f));
            var toEnemy = (aimWorld ?? (pos + new Vector2(0f, comp.Team == "south" ? -10f : 10f))) - pos;
            if (toEnemy.LengthSquared() < 1f)
                return false;

            dir = Vector2.Normalize(toEnemy);
        }
        else
        {
            return false;
        }

        var buildPos = pos + dir * 1.15f;

        // Ensure open walkable street space (never clog a narrow 1-tile doorway!)
        var side = new Vector2(-dir.Y, dir.X);
        if (Cast(null, map, pos, dir, 1.5f, BlockMask, uid, out _, out _)
            || Cast(null, map, buildPos, side, 1.6f, BlockMask, uid, out _, out _)
            || Cast(null, map, buildPos, -side, 1.6f, BlockMask, uid, out _, out _))
        {
            return false;
        }

        // Ensure no doors within 2.4m so Engineers NEVER seal doorways!
        var buildMapCoords = new MapCoordinates(buildPos, map);
        foreach (var _ in _lookup.GetEntitiesInRange<Content.Shared.Doors.Components.DoorComponent>(buildMapCoords, 2.4f, LookupFlags.Static))
            return false;

        comp.EngineerBuildPos = buildPos;
        comp.EngineerBuildDir = dir;
        comp.EngineerBuildFinishAt = now + TimeSpan.FromSeconds(3.0f);
        comp.TacticalMode = MarineTacticalMode.BuildStrongpoint;
        comp.MoveDir = Vector2.Zero;
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Weapons/smash.ogg"), uid, AudioParams.Default.WithVolume(-3f));
        _popup.PopupEntity("Возводит полевой опорник...", uid, PopupType.Small);
        _director.TrySayTactical(uid, comp, TacticalCommsKind.EngineerBuildStart, threatPos ?? (buildPos + dir * 6f), now);
        return true;
    }

    private void ConstructFieldStrongpoint(EntityUid uid, MarineComponent comp, Vector2 center, Vector2 facingDir, MapId map, TimeSpan now)
    {
        if (!_maps.TryFindGridAt(map, center, out var gridUid, out var grid))
            return;

        var dir = facingDir.LengthSquared() > 0.01f ? Vector2.Normalize(facingDir) : new Vector2(0f, -1f);
        var side = new Vector2(-dir.Y, dir.X);

        // Open 3-tile sandbag crescent facing enemy (climbable MarineBarricade, open flanks so A* ALWAYS flows freely!)
        var offsets = new[]
        {
            Vector2.Zero,
            side * 1.0f - dir * 0.25f,
            -side * 1.0f - dir * 0.25f,
        };

        var barricades = new List<EntityUid>(3);
        for (var i = 0; i < offsets.Length; i++)
        {
            var worldPos = center + offsets[i];
            if (!_maps.TryFindGridAt(map, worldPos, out var bGrid, out var bGridComp))
                continue;

            var tile = _maps.TileIndicesFor(bGrid, bGridComp, new EntityCoordinates(bGrid, _maps.WorldToLocal(bGrid, bGridComp, worldPos)));
            var tileCenter = _maps.GridTileToLocal(bGrid, bGridComp, tile);
            var bag = Spawn("MarineBarricade", tileCenter);
            barricades.Add(bag);
        }

        if (barricades.Count == 0)
            return;

        // Place a lit beacon Flare + small forward combat resupply (ammo + bandages) behind the sandbags for players & medics!
        var behindWorld = center - dir * 1.25f;
        var behindCoords = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, behindWorld));

        EntityUid? lightUid = null;
        var flare = Spawn("Flare", behindCoords);
        if (TryComp<Content.Server.Light.Components.ExpendableLightComponent>(flare, out var expLight))
        {
            _expendable.TryActivate((flare, expLight));
            lightUid = flare;
        }

        // Field combat ammo & bandages behind the barricade (South engineers drop South-compatible ammo + bandages!)
        if (comp.Team == "south")
        {
            Spawn("MagazineRifle", behindCoords.Offset(new Vector2(-0.35f, 0.2f)));
            Spawn("MagazineRifle", behindCoords.Offset(new Vector2(0.35f, 0.2f)));
            Spawn("Brutepack", behindCoords.Offset(new Vector2(0f, -0.35f)));
            Spawn("Brutepack", behindCoords.Offset(new Vector2(0.3f, -0.35f)));
        }
        else
        {
            Spawn("Brutepack", behindCoords.Offset(new Vector2(0f, -0.3f)));
        }

        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Weapons/smash.ogg"), uid, AudioParams.Default.WithVolume(-1f));
        _director.RegisterFieldStrongpoint(comp.Team, map, center, dir, uid, barricades, lightUid, now);
        _director.TrySayTactical(uid, comp, TacticalCommsKind.EngineerBuildDone, center, now, urgent: true);
    }

    private bool TryHandlePriorityFlagObjective(
        EntityUid uid,
        MarineComponent comp,
        MarineSquad? squad,
        Vector2 pos,
        MapId map,
        bool hasTarget,
        TimeSpan now,
        out Vector2? goal)
    {
        goal = null;

        // A. SOUTH MARINES: capture ANY nearby unraised flagpole (within 16m, preferring squad's assigned flag!) & HOLD THE POLE!
        if (!comp.Defender && comp.Team == "south")
        {
            Entity<MarineFlagpoleComponent>? nextFlag = null;
            var nextPos = Vector2.Zero;
            var bestScore = float.MaxValue;

            var flags = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
            while (flags.MoveNext(out var flagUid, out var flag, out var fx))
            {
                if (flag.MissionId != comp.MissionId || fx.MapID != map || flag.Raised)
                    continue;

                var fp = _transform.GetWorldPosition(fx);
                if (flag.Raiser == uid)
                {
                    nextFlag = (flagUid, flag);
                    nextPos = fp;
                    break;
                }

                var d = (fp - pos).Length();
                if (d > 16.5f)
                    continue;

                var score = d - (squad != null && squad.AssignedFlagOrder == flag.Order ? 8f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    nextFlag = (flagUid, flag);
                    nextPos = fp;
                }
            }

            if (nextFlag is not { } targetFlag)
                return false;

            comp.Flag = targetFlag.Owner;
            var dist = (nextPos - pos).Length();

            // Already raising -> STAY ANCHORED within 2.2m while shooting back so the 6s raise COMPLETES!
            if (targetFlag.Comp.Raiser == uid)
            {
                comp.State = MarineState.Raise;
                comp.TacticalMode = MarineTacticalMode.Raise;
                ExitProne(uid, comp, now, force: true);
                goal = dist > 2.0f ? nextPos : null;
                return true;
            }

            // Nobody raising yet -> step right up and start raising immediately!
            if (targetFlag.Comp.Raiser == null)
            {
                if (dist <= comp.RaiseRange + 0.5f && _mission.TryBeginRaise(targetFlag, uid))
                {
                    comp.State = MarineState.Raise;
                    comp.TacticalMode = MarineTacticalMode.Raise;
                    _director.TrySayTactical(uid, comp, TacticalCommsKind.FlagPush, nextPos, now);
                    goal = null;
                    return true;
                }

                // Dedicated flag capturer push: half the squad drives straight to the pole even under fire!
                if (dist <= 16.0f && comp.IsBoundGroupA)
                {
                    ExitProne(uid, comp, now, force: true);
                    comp.State = MarineState.Advance;
                    comp.TacticalMode = MarineTacticalMode.Advance;
                    goal = nextPos;
                    return true;
                }
            }
            // Someone else (bot or player!) is raising -> hold tight 360° cover shield around the pole!
            else if (dist < 10.5f && !hasTarget)
            {
                comp.State = MarineState.Guard;
                comp.TacticalMode = MarineTacticalMode.Hold;
                var outward = PersonalOffset(uid);
                var watchThreat = nextPos + Vector2.Normalize(outward) * 14f;
                if (EnsureCoverSolution(uid, comp, pos, watchThreat, nextPos + outward * 3.0f, map, forceReeval: false, now))
                {
                    var cp = comp.TacticalCoverPos!.Value;
                    if ((cp - nextPos).Length() is >= 2.8f and <= 8.5f && (cp - pos).Length() > 0.6f)
                    {
                        goal = cp;
                        return true;
                    }
                }

                goal = dist < 3.2f ? nextPos + outward * 3.2f : null;
                return true;
            }

            return false;
        }

        // B. NORTH ARMY: actively recapture undefended South-held flags & HOLD THE POLE until flipped back!
        if (comp.Defender && comp.Team == "north")
        {
            Entity<MarineFlagpoleComponent>? capFlag = null;
            var capPos = Vector2.Zero;
            var bestDist = squad?.SquadRole == MarineSquadRole.RearInfiltrate ? 22.0f : 16.0f;

            var flags = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
            while (flags.MoveNext(out var flagUid, out var flag, out var fx))
            {
                if (flag.MissionId != comp.MissionId || fx.MapID != map || !flag.Raised)
                    continue;

                var fp = _transform.GetWorldPosition(fx);
                if (flag.RecaptureRaiser == uid)
                {
                    comp.Flag = flagUid;
                    comp.State = MarineState.Raise;
                    comp.TacticalMode = MarineTacticalMode.Raise;
                    ExitProne(uid, comp, now, force: true);
                    goal = (fp - pos).Length() > 2.0f ? fp : null;
                    return true;
                }

                if (flag.RecaptureRaiser != null)
                    continue;

                var d = (fp - pos).Length();
                if (d < bestDist)
                {
                    bestDist = d;
                    capFlag = (flagUid, flag);
                    capPos = fp;
                }
            }

            if (capFlag is { } targetCap)
            {
                if (bestDist <= 2.6f && _mission.TryBeginRecapture(targetCap, uid))
                {
                    comp.Flag = targetCap.Owner;
                    comp.State = MarineState.Raise;
                    comp.TacticalMode = MarineTacticalMode.Raise;
                    _director.TrySayTactical(uid, comp, TacticalCommsKind.FlagRecaptureNorth, capPos, now, urgent: true);
                    goal = null;
                    return true;
                }

                if (!hasTarget && bestDist <= 18.0f)
                {
                    ExitProne(uid, comp, now, force: true);
                    comp.State = MarineState.Advance;
                    comp.TacticalMode = MarineTacticalMode.CounterAttack;
                    goal = capPos;
                    return true;
                }
            }
        }

        return false;
    }

    private bool NeedsFieldCare(EntityUid uid)
    {
        if (_mobState.IsCritical(uid))
            return true;

        return DamageFraction(uid) >= 0.48f;
    }

    private void ApplyFieldTreatment(EntityUid patient, float healAmount)
    {
        if (!Exists(patient) || !TryComp<DamageableComponent>(patient, out var damageable))
            return;

        // Heal physical combat trauma (Blunt, Piercing, Slash, Heat) proportionally
        var heal = new DamageSpecifier();
        heal.DamageDict["Blunt"] = FixedPoint2.New(-healAmount * 0.45f);
        heal.DamageDict["Piercing"] = FixedPoint2.New(-healAmount * 0.70f);
        heal.DamageDict["Slash"] = FixedPoint2.New(-healAmount * 0.45f);
        heal.DamageDict["Heat"] = FixedPoint2.New(-healAmount * 0.25f);
        heal.DamageDict["Asphyxiation"] = FixedPoint2.New(-healAmount * 0.50f);

        _damageable.TryChangeDamage((patient, damageable), heal, ignoreResistances: true, interruptsDoAfters: false);
        _bloodstream.TryModifyBleedAmount(patient, -12f);
        _bloodstream.TryModifyBloodLevel(patient, FixedPoint2.New(40));
    }

    // =========================================================================
    // UNMANNED MACHINE GUN NEST RE-MANNING (NORTH KOREAN SOLDIERS)
    // =========================================================================

    private bool TryManageEmplacementReman(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now, out Vector2? goal)
    {
        goal = null;

        // If already heading to an unmanned MG nest, verify it is still available
        if (comp.TargetEmplacement is { } claimed)
        {
            if (!_emplacement.IsAvailableForReman(claimed, uid, now))
            {
                _emplacement.ReleaseClaim(claimed, uid);
                comp.TargetEmplacement = null;
            }
            else
            {
                var empPos = _transform.GetWorldPosition(claimed);
                var dist = (empPos - pos).Length();
                if (dist <= 1.95f)
                {
                    if (_emplacement.TryOccupyEmplacement(claimed, uid, comp))
                    {
                        comp.TargetEmplacement = null;
                        comp.TacticalRole = MarineRole.Gunner;
                        comp.Static = true;
                        comp.ShootRange = 20f;
                        comp.DeleteGunOnDeath = true;

                        // Equip L6 SAW emplacement machine gun!
                        if (comp.Gun is { } oldGun && Exists(oldGun))
                        {
                            comp.IgnoreRemovalUntil = now + TimeSpan.FromSeconds(1);
                            QueueDel(oldGun);
                            comp.Gun = null;
                        }

                        comp.GunProto = "WeaponHmgNorth";
                        var doctrine = GetDoctrine(comp);
                        comp.EffectiveMagSize = doctrine.MagSize;
                        comp.MagAmmo = doctrine.MagSize;
                        EnsureGun(uid, comp);
                        _director.TrySayTactical(uid, comp, TacticalCommsKind.RemanMg, null, now);
                        return true;
                    }

                    comp.TargetEmplacement = null;
                    return false;
                }

                // Abort if enemy is sitting right on top of the nest
                if (_director.CountEnemiesNear(comp.Team, empPos, map, 5.5f, now, 6f) > 0)
                {
                    _emplacement.ReleaseClaim(claimed, uid);
                    comp.TargetEmplacement = null;
                    return false;
                }

                comp.TacticalMode = MarineTacticalMode.RemanEmplacement;
                goal = empPos;
                return true;
            }
        }

        // Look for a nearby unmanned sandbag MG nest (not bunker) within 14 tiles
        if (_emplacement.TryFindAndClaimReman(uid, pos, map, 14f, now, out var foundEmp))
        {
            var empPos = _transform.GetWorldPosition(foundEmp);
            if (_director.CountEnemiesNear(comp.Team, empPos, map, 6.0f, now, 6f) == 0)
            {
                comp.TargetEmplacement = foundEmp;
                comp.TacticalMode = MarineTacticalMode.RemanEmplacement;
                _director.TrySayTactical(uid, comp, TacticalCommsKind.RemanMg, empPos, now);
                goal = empPos;
                return true;
            }

            _emplacement.ReleaseClaim(foundEmp, uid);
        }

        return false;
    }

    // =========================================================================
    // STRATEGIC OBJECTIVES (SOUTH ASSAULT / NORTH SECTOR & REACTOR DEFENSE)
    // =========================================================================

    private Vector2? Objective(EntityUid uid, MarineComponent comp, MarineSquad? squad, Vector2 pos, MapId map, TimeSpan now)
    {
        if (comp.Defender)
            return Defend(uid, comp, squad, pos, map, now);

        // 0. SQUAD LEADER COHESION: fireteam members stay tight under their Squad Leader (4-5 soldiers per unit!)
        if (squad is { Leader: { } ldr } && Exists(ldr) && _mobState.IsAlive(ldr) && comp.State != MarineState.Raise)
        {
            var ldrPos = _transform.GetWorldPosition(ldr);
            if (uid != ldr)
            {
                var maxLeash = squad.Order is MarineSquadOrder.DeepInfiltrate or MarineSquadOrder.HoldStrongpoint ? 9.5f : 12.5f;
                if ((ldrPos - pos).Length() > maxLeash)
                {
                    comp.State = MarineState.Advance;
                    comp.TacticalMode = MarineTacticalMode.Advance;
                    comp.Running = true;
                    return ldrPos + PersonalOffset(uid) * 2.0f;
                }
            }
            else if (squad.Members.Count >= 3 && (pos - squad.Anchor).Length() > 11.5f)
            {
                // Squad Leader paces stride when teammates lag behind so the squad advances together!
                comp.Running = false;
            }
        }

        if (comp.State != MarineState.Raise)
        {
            var chase = Pursue(uid, comp, pos, now);
            if (chase.Active)
            {
                comp.State = MarineState.Advance;
                comp.TacticalMode = MarineTacticalMode.Advance;
                return chase.Goal;
            }
        }

        // Check team intel ONLY within tight local lane radius (13m normal, 8m for RearInfiltrate) so flankers NEVER abandon their lane!
        var localIntelRange = squad?.SquadRole == MarineSquadRole.RearInfiltrate ? 8.5f : 13.5f;
        if (comp.State != MarineState.Raise
            && _director.GetNearestContact(comp.Team, pos, map, localIntelRange, 8f, now) is { } teamContact)
        {
            comp.State = MarineState.Advance;
            comp.TacticalMode = MarineTacticalMode.Advance;
            return teamContact.Position + PersonalOffset(uid) * 1.4f;
        }

        Entity<MarineFlagpoleComponent>? next = null;
        Entity<MarineFlagpoleComponent>? rally = null;
        var nextPos = Vector2.Zero;
        var rallyPos = Vector2.Zero;

        var flags = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
        while (flags.MoveNext(out var flagUid, out var flag, out var flagXform))
        {
            if (flag.MissionId != comp.MissionId)
                continue;

            if (!flag.Raised)
            {
                var isAssigned = squad != null && squad.AssignedFlagOrder == flag.Order;
                if (isAssigned || next == null || (squad?.AssignedFlagOrder != next.Value.Comp.Order && flag.Order < next.Value.Comp.Order))
                {
                    next = (flagUid, flag);
                    nextPos = _transform.GetWorldPosition(flagXform);
                }
            }
            else if (rally == null || flag.Order >= rally.Value.Comp.Order)
            {
                rally = (flagUid, flag);
                rallyPos = _transform.GetWorldPosition(flagXform);
            }
        }

        if (next is not { } nextFlag)
        {
            comp.Flag = rally?.Owner;
            return Hunt(uid, comp, pos, rally != null ? rallyPos : null, now);
        }

        comp.Flag = nextFlag.Owner;

        // Mechanized infantry escort: stay 4.5-6.5m behind & flanking an allied ACV-30 armored vehicle!
        if (squad is { Order: MarineSquadOrder.EscortVehicle, EscortVehicle: { } veh } && Exists(veh))
        {
            var vehXform = Transform(veh);
            if (vehXform.MapID == map)
            {
                var vehPos = _transform.GetWorldPosition(vehXform);
                var vehFwd = _transform.GetWorldRotation(vehXform).ToWorldVec();
                var vehSide = new Vector2(-vehFwd.Y, vehFwd.X);
                var sideSign = comp.IsBoundGroupA ? 1f : -1f;
                var escortSpot = vehPos - vehFwd * 4.5f + vehSide * (3.2f * sideSign);
                var distToVeh = (vehPos - pos).Length();
                if (distToVeh < 22f && (escortSpot - pos).Length() > 2.2f)
                {
                    comp.TacticalMode = MarineTacticalMode.EscortVehicle;
                    return escortSpot;
                }
            }
        }

        // If squad is ordered to support a nearby South player pushing ahead, stay in mutual support range!
        if (squad is { Order: MarineSquadOrder.SupportPlayer, SupportedPlayer: { } player }
            && Exists(player) && _mobState.IsAlive(player))
        {
            var playerPos = _transform.GetWorldPosition(player);
            var distToPlayer = (playerPos - pos).Length();
            if (distToPlayer is > 4.5f and < 28f)
            {
                comp.TacticalMode = MarineTacticalMode.Advance;
                return playerPos + PersonalOffset(uid) * 2.0f;
            }
        }

        // MULTI-LANE SQUAD OBJECTIVE EXECUTION: follow the Squad's assigned West/East/Rear/Strongpoint lane instead of piling on Flag 0!
        if (squad != null && squad.ObjectivePos != Vector2.Zero)
        {
            var distToSquadObj = (squad.ObjectivePos - pos).Length();
            var isDifferentFromFlag = (squad.ObjectivePos - nextPos).Length() > 11f;

            if (squad.Order == MarineSquadOrder.HoldStrongpoint)
            {
                if (distToSquadObj > 6.5f)
                {
                    comp.State = MarineState.Advance;
                    comp.TacticalMode = MarineTacticalMode.Advance;
                    return squad.ObjectivePos + PersonalOffset(uid) * 2.0f;
                }

                // Hold around the engineer's sandbags / crossroads watching south!
                comp.State = MarineState.Guard;
                comp.TacticalMode = MarineTacticalMode.Overwatch;
                if (_director.TryGetNearestStrongpoint(comp.Team, map, pos, 10f, out var sp)
                    && (sp.BehindPos - pos).Length() > 1.3f)
                {
                    return sp.BehindPos;
                }

                return null;
            }

            if (squad.Order == MarineSquadOrder.DeepInfiltrate
                || squad.SquadRole is MarineSquadRole.WestFlank or MarineSquadRole.EastFlank or MarineSquadRole.RearInfiltrate
                || isDifferentFromFlag)
            {
                // Only hijack onto a flagpole if we are physically close (<12m) to our target flag
                if ((nextPos - pos).Length() > 12f)
                {
                    comp.State = MarineState.Advance;
                    comp.TacticalMode = squad.Order == MarineSquadOrder.DeepInfiltrate
                        ? MarineTacticalMode.Flank
                        : MarineTacticalMode.Advance;
                    comp.Holding = false;
                    return squad.ObjectivePos + PersonalOffset(uid) * 1.9f;
                }
            }
        }

        if (rally is { } rallyFlag
            && comp.State != MarineState.Raise
            && squad?.SquadRole == MarineSquadRole.MainAssault
            && now - rallyFlag.Comp.RaisedAt < TimeSpan.FromSeconds(comp.GatherMaxWait))
        {
            var near = CountMarinesNear(comp.MissionId, rallyPos, comp.GatherRadius);
            var distToRally = (rallyPos - pos).Length();

            if (near < comp.GatherCount || distToRally > comp.GatherRadius)
            {
                comp.State = MarineState.Gather;
                comp.TacticalMode = MarineTacticalMode.Gather;

                if (Far(comp, distToRally))
                    return rallyPos + PersonalOffset(uid) * 1.6f;

                return null;
            }
        }

        var distToFlag = (nextPos - pos).Length();

        if (nextFlag.Comp.Raiser == uid)
        {
            comp.State = MarineState.Raise;
            comp.TacticalMode = MarineTacticalMode.Raise;
            return null;
        }

        // Only begin raising flag if immediate vicinity isn't swarming with unengaged enemies right next to us
        if (distToFlag <= comp.RaiseRange && nextFlag.Comp.Raiser == null
            && _mission.TryBeginRaise(nextFlag, uid))
        {
            comp.State = MarineState.Raise;
            comp.TacticalMode = MarineTacticalMode.Raise;
            return null;
        }

        // Cover the soldier or player currently raising the flagpole with a real 360° hard-cover perimeter!
        if (nextFlag.Comp.Raiser != null)
        {
            if (distToFlag < 9.5f)
            {
                comp.State = MarineState.Guard;
                comp.TacticalMode = MarineTacticalMode.Hold;
                var outwardDir = PersonalOffset(uid);
                var watchThreat = nextPos + Vector2.Normalize(outwardDir) * 14f;

                if (EnsureCoverSolution(uid, comp, pos, watchThreat, nextPos + outwardDir * 3.0f, map, forceReeval: false, now))
                {
                    var cp = comp.TacticalCoverPos!.Value;
                    if ((cp - nextPos).Length() is >= 3.0f and <= 8.5f && (cp - pos).Length() > 0.6f)
                        return cp;
                }

                if (distToFlag < 3.4f)
                    return nextPos + outwardDir * 3.2f;

                _director.TrySayTactical(uid, comp, TacticalCommsKind.FlagPush, nextPos, now);
                return null;
            }
        }

        comp.State = MarineState.Advance;
        comp.TacticalMode = MarineTacticalMode.Advance;
        comp.Holding = false;
        return nextPos + PersonalOffset(uid) * 1.8f;
    }

    private Vector2? Defend(EntityUid uid, MarineComponent comp, MarineSquad? squad, Vector2 pos, MapId map, TimeSpan now)
    {
        comp.Home ??= pos;
        var home = comp.Home.Value;
        comp.State = MarineState.Guard;
        comp.TacticalMode = MarineTacticalMode.Hold;

        // 0. SQUAD LEADER COHESION (North squads stay tight 4-5 soldier fireteams under their Squad Leader!)
        if (squad is { Leader: { } ldr } && Exists(ldr) && _mobState.IsAlive(ldr) && comp.State != MarineState.Raise)
        {
            var ldrPos = _transform.GetWorldPosition(ldr);
            if (uid != ldr)
            {
                var maxLeash = squad.Order is MarineSquadOrder.DeepInfiltrate or MarineSquadOrder.HoldStrongpoint ? 9.5f : 12.5f;
                if ((ldrPos - pos).Length() > maxLeash)
                {
                    comp.State = MarineState.Advance;
                    comp.TacticalMode = MarineTacticalMode.Advance;
                    comp.Running = true;
                    return ldrPos + PersonalOffset(uid) * 2.0f;
                }
            }
            else if (squad.Members.Count >= 3 && (pos - squad.Anchor).Length() > 11.5f)
            {
                comp.Running = false;
            }
        }

        // 1. Partisan hunt priority (for MP / North troops during partisan bombing event)
        if (comp.Hunt is { } hunt && Exists(hunt) && !_mobState.IsDead(hunt))
        {
            var huntPos = _transform.GetWorldPosition(hunt);
            if ((huntPos - pos).Length() > 2.2f)
            {
                comp.State = MarineState.Advance;
                comp.TacticalMode = MarineTacticalMode.Advance;
                return huntPos;
            }

            return null;
        }

        // 2. Theater HQ Orders: QRF Counter-Attack, Deep Rear Infiltration, Reactor Defense, Sector Reinforcement, Pincer!
        if (squad != null && squad.Order is MarineSquadOrder.QrfCounterAttack or MarineSquadOrder.DeepInfiltrate or MarineSquadOrder.DefendReactor or MarineSquadOrder.ReinforceSector or MarineSquadOrder.PincerAttack)
        {
            var objDist = (squad.ObjectivePos - pos).Length();
            if (objDist > 5.0f)
            {
                comp.State = MarineState.Advance;
                comp.TacticalMode = squad.Order == MarineSquadOrder.QrfCounterAttack
                    ? MarineTacticalMode.CounterAttack
                    : squad.Order == MarineSquadOrder.DeepInfiltrate
                        ? MarineTacticalMode.Flank
                        : MarineTacticalMode.Advance;
                return squad.ObjectivePos + PersonalOffset(uid) * 2.1f;
            }

            // Reached contested sector without visual contact -> hold sharp Overwatch on the approach!
            comp.OverwatchPos = squad.ObjectivePos;
            comp.OverwatchUntil = now + TimeSpan.FromSeconds(5.5);
        }

        // 2a. Engineer Fortification Strongpoint Hold (БАСТИОН): move to assigned junction & anchor sandbags!
        if (squad is { Order: MarineSquadOrder.HoldStrongpoint })
        {
            var objDist = (squad.ObjectivePos - pos).Length();
            if (objDist > 6.5f)
            {
                comp.State = MarineState.Advance;
                comp.TacticalMode = MarineTacticalMode.Advance;
                return squad.ObjectivePos + PersonalOffset(uid) * 2.0f;
            }

            if (_director.TryGetNearestStrongpoint(comp.Team, map, pos, 10f, out var sp)
                && (sp.BehindPos - pos).Length() > 1.3f)
            {
                comp.TacticalMode = MarineTacticalMode.InCover;
                return sp.BehindPos;
            }

            comp.TacticalMode = MarineTacticalMode.Overwatch;
            return null;
        }

        // 2b. Sector Deployment & Prepared Urban Ambush (move onto assigned lane/flag sector FIRST, then take building cover!)
        if (squad != null && squad.Order is MarineSquadOrder.Ambush or MarineSquadOrder.HoldSector)
        {
            var sectorDist = (squad.ObjectivePos - pos).Length();
            if (sectorDist > 10.5f && squad.ObjectivePos != Vector2.Zero)
            {
                comp.State = MarineState.Advance;
                comp.TacticalMode = MarineTacticalMode.Advance;
                return squad.ObjectivePos + PersonalOffset(uid) * 2.1f;
            }

            var watchPos = squad.ObjectivePos;
            if ((watchPos - pos).Length() < 4f)
                watchPos = pos + new Vector2(0f, 14f); // Watch north-to-south street axis

            comp.TacticalMode = MarineTacticalMode.Ambush;
            if (EnsureCoverSolution(uid, comp, pos, watchPos, pos, map, forceReeval: false, now, requirePeek: true))
            {
                var cp = comp.TacticalCoverPos!.Value;
                if ((cp - pos).Length() > 0.6f)
                    return cp;

                squad.AmbushArmed = true;
                comp.CoverThreatPos = watchPos;
                return null;
            }

            squad.AmbushArmed = true;
            comp.CoverThreatPos = watchPos;
            return null;
        }

        // 3. Respond to shared team intel ONLY within lane discipline radius (QRF MobileReserve = 38m, Flankers = 18m, RearInfiltrate = 12m!)
        var intelRange = squad?.SquadRole switch
        {
            MarineSquadRole.MobileReserve => 38f,
            MarineSquadRole.RearInfiltrate => 12f,
            MarineSquadRole.WestFlank or MarineSquadRole.EastFlank or MarineSquadRole.EngineerSupport => 18f,
            _ => 24f,
        };
        if (_director.GetNearestContact(comp.Team, pos, map, intelRange, 10f, now) is { } intel)
        {
            var fromHome = (intel.Position - home).Length();
            var leashLimit = (comp.TacticalRole == MarineRole.Elite || comp.IsQrfUnit) ? 140f : comp.Leash + 24f;
            if (fromHome <= leashLimit)
            {
                var distToIntel = (intel.Position - pos).Length();
                if (distToIntel > GetDoctrine(comp).OptimalRange)
                {
                    comp.State = MarineState.Advance;
                    comp.TacticalMode = MarineTacticalMode.Advance;
                    return intel.Position + PersonalOffset(uid) * 1.5f;
                }

                // Close to reported intel without sight -> enter corner Overwatch!
                comp.OverwatchPos = intel.Position;
                comp.OverwatchUntil = now + TimeSpan.FromSeconds(6.5);
            }
        }

        // 4. Respond to hostile gunfire / explosions from the acoustic bus!
        if (comp.HeardPoint == null
            && _director.TryGetNearestHostileSound(comp.Team, pos, map, 30f, 4.5f, now, out var sound)
            && (comp.IsQrfUnit || (sound.Position - home).Length() < comp.Leash + 22f))
        {
            comp.HeardPoint = sound.Position + new Vector2(_random.NextFloat(-2.5f, 2.5f), _random.NextFloat(-2.5f, 2.5f));
            comp.HeardUntil = now + TimeSpan.FromSeconds(14);
        }

        if (comp.HeardPoint is { } heard)
        {
            if (now >= comp.HeardUntil)
            {
                comp.HeardPoint = null;
            }
            else if ((heard - pos).Length() < 6.5f)
            {
                // FIX BUG 1: Transition into tactical Corner Overwatch instead of dropping back to roaming!
                comp.OverwatchPos = heard;
                comp.OverwatchUntil = now + TimeSpan.FromSeconds(7.0);
                comp.HeardPoint = null;
            }
            else
            {
                comp.State = MarineState.Advance;
                comp.TacticalMode = MarineTacticalMode.Advance;
                return heard;
            }
        }

        // 4b. Active Corner Overwatch: hold cover/corner aiming toward last heard/reported threat while flankers clear!
        if (comp.OverwatchPos is { } owPos && now < comp.OverwatchUntil)
        {
            comp.TacticalMode = MarineTacticalMode.Overwatch;
            if (comp.Flanker && (owPos - pos).Length() > 2.6f && (comp.OverwatchUntil - now).TotalSeconds < 4.5)
            {
                // Aggressive flanker slices the corner to hunt the hiding target!
                comp.State = MarineState.Advance;
                return owPos;
            }

            if (EnsureCoverSolution(uid, comp, pos, owPos, pos, map, forceReeval: false, now, requirePeek: true))
            {
                var cp = comp.TacticalCoverPos!.Value;
                if ((cp - pos).Length() > 0.6f)
                    return cp;
            }

            return null;
        }

        // 5. Pursue remembered enemy within leash (unrestricted for QRF/Elites)
        var pursuit = Pursue(uid, comp, pos, now);
        if (pursuit.Active)
        {
            if (!comp.IsQrfUnit && comp.TacticalRole != MarineRole.Elite
                && pursuit.Goal is { } chase && (chase - home).Length() > comp.Leash + 22f)
            {
                comp.MemTarget = null;
                comp.MemTrail.Clear();
            }
            else
            {
                comp.State = MarineState.Advance;
                comp.TacticalMode = MarineTacticalMode.Advance;
                return pursuit.Goal;
            }
        }

        // 6. Peacetime Patrol (for MP / Officer assembly ONLY BEFORE the invasion starts!)
        var warStarted = _mission.IsMissionStarted(comp.MissionId);
        if (!warStarted)
        {
            if (comp.PatrolGoal is { } patrol)
            {
                comp.Running = false;
                return (patrol - pos).Length() > 1.5f ? patrol : null;
            }

            if (comp.Police && comp.PatrolPoints is { Count: > 0 })
                return null;
        }

        // 7. Calm tactical patrol around home post (if war has started, stay alert near indoor cover rather than aimlessly wandering!)
        comp.Running = false;
        if (now >= comp.NextRoam || comp.RoamPoint == null)
        {
            comp.NextRoam = now + TimeSpan.FromSeconds(_random.NextFloat(6f, 12f));
            comp.RoamPoint = home + new Vector2(_random.NextFloat(-5f, 5f), _random.NextFloat(-5f, 5f));
        }

        if (comp.RoamPoint is { } point && (point - pos).Length() > 1.5f)
            return point;

        return null;
    }

    private (bool Active, Vector2? Goal) Pursue(EntityUid uid, MarineComponent comp, Vector2 pos, TimeSpan now)
    {
        if (comp.Target != null)
            return (false, null);

        if (comp.MemTarget is not { } remembered || !Exists(remembered) || _mobState.IsDead(remembered)
            || now - comp.MemSeen > TimeSpan.FromSeconds(comp.MemorySeconds))
        {
            comp.MemTarget = null;
            comp.MemTrail.Clear();
            return (false, null);
        }

        var since = (float) (now - comp.MemSeen).TotalSeconds;
        if (since < 1.0f && comp.Defender)
            return (true, null);

        var map = Transform(uid).MapID;
        var trail = comp.MemTrail;

        for (var i = trail.Count - 1; i >= 0; i--)
        {
            if ((trail[i] - pos).Length() < 2.4f)
            {
                trail.RemoveRange(0, i + 1);
                break;
            }
        }

        Vector2 target;
        if (trail.Count > 0)
        {
            target = trail[^1];
            for (var i = trail.Count - 1; i >= 0; i--)
            {
                var delta = trail[i] - pos;
                var len = delta.Length();
                if (len < 0.5f || !Cast(null, map, pos, delta / len, len, BlockMask, uid, out _, out _))
                {
                    target = trail[i];
                    break;
                }
            }
        }
        else
        {
            var offset = comp.MemVel * MathF.Min(since, 5f);
            if (offset.Length() > 12f)
                offset = Vector2.Normalize(offset) * 12f;

            target = comp.MemPos + offset;

            if ((target - pos).Length() < 2.8f)
            {
                if (now >= comp.NextSearch || comp.SearchPoint == null)
                {
                    comp.NextSearch = now + TimeSpan.FromSeconds(2.8f);
                    comp.SearchPoint = comp.MemPos + new Vector2(_random.NextFloat(-7f, 7f), _random.NextFloat(-7f, 7f));
                }

                target = comp.SearchPoint ?? target;
            }
        }

        return (true, target);
    }

    private Vector2? Hunt(EntityUid uid, MarineComponent comp, Vector2 pos, Vector2? anchor, TimeSpan now)
    {
        comp.State = MarineState.Hunt;
        comp.TacticalMode = MarineTacticalMode.Hunt;

        if (now >= comp.NextRoam || comp.RoamPoint == null)
        {
            comp.NextRoam = now + TimeSpan.FromSeconds(_random.NextFloat(2f, 4f));
            comp.RoamPoint = null;

            var xform = Transform(uid);
            var coords = new MapCoordinates(pos, xform.MapID);
            var flags = LookupFlags.Static | LookupFlags.Dynamic | LookupFlags.Uncontained;
            var bestDist = float.MaxValue;

            foreach (var (ent, _) in _lookup.GetEntitiesInRange<Content.Shared._Nestation.XenoHive.XenoCasteComponent>(coords, 60f, flags))
            {
                if (_mobState.IsDead(ent))
                    continue;

                var p = _transform.GetWorldPosition(ent);
                var d = (p - pos).Length();
                if (d < bestDist)
                {
                    bestDist = d;
                    comp.RoamPoint = p;
                }
            }

            foreach (var (ent, _) in _lookup.GetEntitiesInRange<MarineComponent>(coords, 60f, flags))
            {
                if (!IsEnemy(comp, ent))
                    continue;

                var p = _transform.GetWorldPosition(ent);
                var d = (p - pos).Length();
                if (d < bestDist)
                {
                    bestDist = d;
                    comp.RoamPoint = p;
                }
            }

            foreach (var (ent, _) in _lookup.GetEntitiesInRange<Content.Server._Nestation.NorthKoreanGuard.NorthKoreanGuardComponent>(coords, 60f, flags))
            {
                if (!IsEnemy(comp, ent))
                    continue;

                var p = _transform.GetWorldPosition(ent);
                var d = (p - pos).Length();
                if (d < bestDist)
                {
                    bestDist = d;
                    comp.RoamPoint = p;
                }
            }

            if (comp.RoamPoint == null)
            {
                foreach (var (ent, _) in _lookup.GetEntitiesInRange<Content.Shared._Nestation.XenoHive.XenoHiveStructureComponent>(coords, 60f, flags))
                {
                    var p = _transform.GetWorldPosition(ent);
                    var d = (p - pos).Length();
                    if (d < bestDist)
                    {
                        bestDist = d;
                        comp.RoamPoint = p;
                    }
                }
            }

            if (comp.RoamPoint == null)
            {
                var center = anchor ?? pos;
                comp.RoamPoint = center + new Vector2(_random.NextFloat(-12f, 12f), _random.NextFloat(-12f, 12f));
            }
        }

        if (comp.RoamPoint is { } point && Far(comp, (point - pos).Length()))
            return point;

        return null;
    }

    private int CountMarinesNear(string missionId, Vector2 center, float radius)
    {
        var count = 0;
        var radiusSq = radius * radius;
        var query = EntityQueryEnumerator<MarineComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var marine, out var xform))
        {
            if (marine.MissionId != missionId || marine.Passive || _mobState.IsDead(uid))
                continue;

            if ((_transform.GetWorldPosition(xform) - center).LengthSquared() <= radiusSq)
                count++;
        }

        return count;
    }

    private void StartBuild(EntityUid uid, MarineComponent comp, Vector2 pos, Vector2 targetPos, TransformComponent xform, TimeSpan now)
    {
        comp.NextBuild = now + TimeSpan.FromSeconds(8);

        var dir = targetPos - pos;
        if (dir.LengthSquared() < 0.01f)
            return;

        var spot = pos + Vector2.Normalize(dir) * 1.4f;
        var box = Box2.CenteredAround(spot, new Vector2(0.8f, 0.8f));

        if (_physics.GetCollidingEntities(xform.MapID, in box).Any())
            return;

        foreach (var (other, _) in _lookup.GetEntitiesInRange<MarineComponent>(new MapCoordinates(spot, xform.MapID), 0.9f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other != uid)
                return;
        }

        comp.BuildAt = now + TimeSpan.FromSeconds(1.6);
        comp.BuildPos = spot;
        _transform.SetWorldRotation(uid, dir.ToWorldAngle());
        _popup.PopupEntity(Loc.GetString("marine-barricade-building"), uid, PopupType.Small);
    }

    private void FinishBuild(EntityUid uid, MarineComponent comp, TransformComponent xform, Vector2 pos, TimeSpan now)
    {
        comp.BuildAt = null;
        comp.Barricades++;
        comp.NextBuild = now + TimeSpan.FromSeconds(28);

        Spawn(comp.Barricade, xform.Coordinates.Offset(comp.BuildPos - pos));
        comp.NextCover = now;
    }
}

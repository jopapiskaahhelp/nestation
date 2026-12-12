// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineSystem
{
    private static readonly SoundPathSpecifier RifleMagOut = new("/Audio/Weapons/Guns/MagOut/ltrifle_magout.ogg");
    private static readonly SoundPathSpecifier RifleMagIn = new("/Audio/Weapons/Guns/MagIn/ltrifle_magin.ogg");
    private static readonly SoundPathSpecifier SmgMagOut = new("/Audio/Weapons/Guns/MagOut/smg_magout.ogg");
    private static readonly SoundPathSpecifier SmgMagIn = new("/Audio/Weapons/Guns/MagIn/smg_magin.ogg");
    private static readonly SoundPathSpecifier LmgMagOut = new("/Audio/Weapons/Guns/MagOut/lmg_magout.ogg");
    private static readonly SoundPathSpecifier LmgMagIn = new("/Audio/Weapons/Guns/MagIn/lmg_magin.ogg");
    private static readonly SoundPathSpecifier RevolverMagOut = new("/Audio/Weapons/Guns/MagOut/revolver_magout.ogg");
    private static readonly SoundPathSpecifier RevolverMagIn = new("/Audio/Weapons/Guns/MagIn/revolver_magin.ogg");
    private static readonly SoundPathSpecifier ShotgunInsert = new("/Audio/Weapons/Guns/MagIn/shotgun_insert.ogg");

    private WeaponDoctrine GetDoctrine(MarineComponent comp)
    {
        var gunId = comp.GunProto.Id;

        // v6.0 Human-Viewport Ranges (7.5 - 11.5 tiles max -> if a bot can shoot you, you can see them on screen!)
        if (gunId.Contains("Hmg", StringComparison.OrdinalIgnoreCase) || comp.TacticalRole == MarineRole.Gunner)
        {
            return new WeaponDoctrine(
                MinRange: 3.5f,
                OptimalRange: 8.5f,
                MaxRange: 11.5f,
                BurstMin: 5,
                BurstMax: 10,
                ShotGap: 0.11f,
                BurstPauseMin: 0.55f,
                BurstPauseMax: 1.05f,
                MagSize: 65,
                ReloadSeconds: 3.5f,
                PrefersProne: false,
                PrefersSuppress: true,
                PrefersClose: false);
        }

        if (gunId.Contains("Shotgun", StringComparison.OrdinalIgnoreCase) || comp.TacticalRole == MarineRole.Breacher)
        {
            return new WeaponDoctrine(
                MinRange: 1.5f,
                OptimalRange: 4.2f,
                MaxRange: 7.5f,
                BurstMin: 1,
                BurstMax: 2,
                ShotGap: 0.58f,
                BurstPauseMin: 0.45f,
                BurstPauseMax: 0.85f,
                MagSize: 6,
                ReloadSeconds: 2.3f,
                PrefersProne: false,
                PrefersSuppress: false,
                PrefersClose: true);
        }

        if (gunId.Contains("Estoc", StringComparison.OrdinalIgnoreCase) || comp.TacticalRole == MarineRole.Marksman)
        {
            return new WeaponDoctrine(
                MinRange: 5.5f,
                OptimalRange: 9.0f,
                MaxRange: 11.5f,
                BurstMin: 1,
                BurstMax: 2,
                ShotGap: 0.46f,
                BurstPauseMin: 0.60f,
                BurstPauseMax: 1.05f,
                MagSize: 16,
                ReloadSeconds: 2.4f,
                PrefersProne: true,
                PrefersSuppress: false,
                PrefersClose: false);
        }

        if (gunId.Contains("Drozd", StringComparison.OrdinalIgnoreCase) || gunId.Contains("Smg", StringComparison.OrdinalIgnoreCase)
            || comp.TacticalRole == MarineRole.Assault)
        {
            return new WeaponDoctrine(
                MinRange: 2.0f,
                OptimalRange: 5.8f,
                MaxRange: 8.5f,
                BurstMin: 3,
                BurstMax: 5,
                ShotGap: 0.15f,
                BurstPauseMin: 0.42f,
                BurstPauseMax: 0.85f,
                MagSize: 30,
                ReloadSeconds: 2.1f,
                PrefersProne: false,
                PrefersSuppress: true,
                PrefersClose: true);
        }

        if (gunId.Contains("Revolver", StringComparison.OrdinalIgnoreCase) || gunId.Contains("Python", StringComparison.OrdinalIgnoreCase))
        {
            return new WeaponDoctrine(
                MinRange: 2.5f,
                OptimalRange: 6.5f,
                MaxRange: 9.0f,
                BurstMin: 1,
                BurstMax: 2,
                ShotGap: 0.42f,
                BurstPauseMin: 0.55f,
                BurstPauseMax: 0.95f,
                MagSize: 6,
                ReloadSeconds: 2.3f,
                PrefersProne: false,
                PrefersSuppress: false,
                PrefersClose: false);
        }

        // Standard Assault Rifle (Lecter / AKMS)
        return new WeaponDoctrine(
            MinRange: 3.0f,
            OptimalRange: 7.2f,
            MaxRange: 9.5f,
            BurstMin: 2,
            BurstMax: 4,
            ShotGap: 0.21f,
            BurstPauseMin: 0.48f,
            BurstPauseMax: 0.92f,
            MagSize: 28,
            ReloadSeconds: 2.4f,
            PrefersProne: false,
            PrefersSuppress: true,
            PrefersClose: false);
    }

    private (SoundPathSpecifier Out, SoundPathSpecifier In) GetReloadSounds(MarineComponent comp)
    {
        var gunId = comp.GunProto.Id;
        if (gunId.Contains("Hmg", StringComparison.OrdinalIgnoreCase))
            return (LmgMagOut, LmgMagIn);
        if (gunId.Contains("Shotgun", StringComparison.OrdinalIgnoreCase))
            return (ShotgunInsert, ShotgunInsert);
        if (gunId.Contains("Drozd", StringComparison.OrdinalIgnoreCase) || gunId.Contains("Smg", StringComparison.OrdinalIgnoreCase))
            return (SmgMagOut, SmgMagIn);
        if (gunId.Contains("Revolver", StringComparison.OrdinalIgnoreCase) || gunId.Contains("Python", StringComparison.OrdinalIgnoreCase))
            return (RevolverMagOut, RevolverMagIn);

        return (RifleMagOut, RifleMagIn);
    }

    private bool IsReloading(MarineComponent comp, TimeSpan now)
    {
        return comp.ReloadUntil != TimeSpan.Zero && now < comp.ReloadUntil;
    }

    private void StartReload(EntityUid uid, MarineComponent comp, TimeSpan now)
    {
        if (IsReloading(comp, now))
            return;

        // Higher-skill troops reload noticeably faster
        var speedMod = MathHelper.Lerp(1.15f, 0.78f, comp.EffectiveSkill);
        comp.ReloadUntil = now + TimeSpan.FromSeconds(comp.EffectiveReloadTime * speedMod);
        comp.BurstLeft = 0;

        var (magOut, _) = GetReloadSounds(comp);
        _audio.PlayPvs(magOut, uid, AudioParams.Default.WithVolume(-2f));
        _director.TrySayTactical(uid, comp, TacticalCommsKind.Reloading, null, now);
    }

    private void UpdateReloadState(EntityUid uid, MarineComponent comp, TimeSpan now)
    {
        if (comp.ReloadUntil == TimeSpan.Zero)
        {
            // Opportunistic tactical reload behind cover / out of direct sight when magazine is low
            if (comp.Target == null && !comp.IsPeeking && comp.MagAmmo <= Math.Max(2, comp.EffectiveMagSize / 4)
                && (now - comp.LastSeen).TotalSeconds > 1.8)
            {
                StartReload(uid, comp, now);
            }

            return;
        }

        if (now < comp.ReloadUntil)
            return;

        comp.ReloadUntil = TimeSpan.Zero;
        comp.MagAmmo = comp.EffectiveMagSize;

        var (_, magIn) = GetReloadSounds(comp);
        _audio.PlayPvs(magIn, uid, AudioParams.Default.WithVolume(-2f));
    }

    private void ExecuteCombatActions(
        EntityUid uid,
        MarineComponent comp,
        MarineSquad? squad,
        Entity<GunComponent> gun,
        TransformComponent xform,
        Vector2 pos,
        MapId map,
        bool hasTarget,
        Vector2 targetPos,
        float targetDist,
        float suppression,
        TimeSpan now)
    {
        var doctrine = GetDoctrine(comp);
        comp.AimHoldStill = false;

        // Reloading blocks firing and encourages ducking/staying behind cover
        if (IsReloading(comp, now))
        {
            if (suppression > 0.45f && !comp.Static)
                EnterProne(uid, comp, now, 1.4f);
            return;
        }

        // Heavy suppression reaction: hit the dirt if exposed without immediate cover!
        if (suppression >= 0.60f && !comp.Static)
        {
            _director.TrySayTactical(uid, comp, TacticalCommsKind.Suppressed, comp.ThreatOrigin ?? targetPos, now);

            var inSafeCover = comp.TacticalCoverPos is { } cp && (cp - pos).Length() < 1.1f && !comp.IsPeeking;
            if (!inSafeCover && comp.TacticalMode != MarineTacticalMode.EvadeHazard)
            {
                // If cover is far (>4 tiles) or none exists, drop prone immediately to shrink profile & stabilize!
                var coverClose = comp.TacticalCoverPos is { } c && (c - pos).Length() <= 4.5f;
                if (!coverClose)
                    EnterProne(uid, comp, now, 1.8f);
            }
        }

        // Player-ordered sustained suppression toward player's aimed sector
        if (!hasTarget
            && (squad is { Order: MarineSquadOrder.PlayerSuppress }
                || (comp.DirectPlayerOrder == PlayerCommandKind.Suppress && now < comp.DirectOrderUntil)))
        {
            comp.SuppressPos = squad is { Order: MarineSquadOrder.PlayerSuppress }
                ? squad.PlayerOrderPos
                : comp.DirectOrderPos;
            comp.SuppressUntil = now + TimeSpan.FromSeconds(1.8);
        }

        // Toss tactical ordnance IN STRIDE (parallel with movement — no sequential stop-wait-throw!)
        var threwOrdnance = !comp.Static && TryUseOrdnance(uid, comp, squad, pos, map, hasTarget, targetPos, targetDist, suppression, now);
        if (threwOrdnance)
            return;

        // Direct visual engagement: plant & brace behind cover/barricades instead of frantic arcade run-and-gun!
        if (hasTarget && comp.Target is { } target)
        {
            // Shellshocked bots stagger and miss shots briefly after nearby explosions!
            if (now < comp.ConcussedUntil && _random.Prob(0.55f))
                return;

            var bracedPosture = comp.TacticalMode is MarineTacticalMode.PeekFire
                or MarineTacticalMode.InCover
                or MarineTacticalMode.Overwatch
                or MarineTacticalMode.Ambush
                or MarineTacticalMode.Hold
                or MarineTacticalMode.BoundCover
                or MarineTacticalMode.PlayerHold
                or MarineTacticalMode.Suppress;

            if (!comp.Static && bracedPosture)
            {
                if (doctrine.PrefersProne && targetDist > 6.5f && comp.TacticalMode != MarineTacticalMode.PeekFire)
                    EnterProne(uid, comp, now, 2.2f);
                else
                    comp.AimHoldStill = true;
            }

            // Don't waste aimed bursts when severely suppressed — snap a wild suppressive shot or duck!
            if (suppression > 0.72f && !comp.Static && comp.TacticalRole != MarineRole.Elite)
            {
                if (_random.Prob(0.40f))
                    FireControlledBurst(uid, comp, gun, doctrine, xform, pos, targetPos, target, targetDist, suppression, suppressiveOnly: true, now);
                return;
            }

            FireControlledBurst(uid, comp, gun, doctrine, xform, pos, targetPos, target, targetDist, suppression, suppressiveOnly: false, now);
            return;
        }

        // Suppressive fire on enemy cover corner / smoke screen / player-marked sector (triggers real FlyBy suppression!)
        if (comp.SuppressPos is { } supPos && now < comp.SuppressUntil && comp.MagAmmo > Math.Max(3, comp.EffectiveMagSize / 4))
        {
            var supDist = (supPos - pos).Length();
            if (supDist > 2.5f && supDist <= doctrine.MaxRange + 3f)
            {
                // Aim slightly past the cover edge (or sweep directly through smoke for MG gunners & suppressors!)
                if (TryFindSuppressPoint(uid, comp, pos, supPos, map, out var firePoint))
                {
                    if (!comp.Static && suppression < 0.35f
                        && comp.TacticalMode is MarineTacticalMode.BoundCover or MarineTacticalMode.Suppress or MarineTacticalMode.Hold or MarineTacticalMode.Overwatch)
                    {
                        comp.AimHoldStill = true;
                    }

                    FireControlledBurst(uid, comp, gun, doctrine, xform, pos, firePoint, null, supDist, suppression, suppressiveOnly: true, now);
                }
            }
        }
    }

    private void FireControlledBurst(
        EntityUid uid,
        MarineComponent comp,
        Entity<GunComponent> gun,
        WeaponDoctrine doctrine,
        TransformComponent xform,
        Vector2 pos,
        Vector2 rawTargetPos,
        EntityUid? target,
        float targetDist,
        float suppression,
        bool suppressiveOnly,
        TimeSpan now)
    {
        var delta = rawTargetPos - pos;
        if (delta.LengthSquared() > 0.0001f)
            _transform.SetWorldRotation(uid, delta.ToWorldAngle());

        if (now < comp.AimReadyAt || now < comp.BurstPauseUntil || now < comp.NextShot)
            return;

        if (comp.MagAmmo <= 0)
        {
            StartReload(uid, comp, now);
            return;
        }

        if (target is { } t)
        {
            var lane = CheckFiringLane(uid, comp, pos, t, xform.MapID, out var sidestep);
            if (lane == FiringLaneResult.BlockedByObstacle)
                return;

            if (lane == FiringLaneResult.BlockedByAlly)
            {
                if (!comp.Static && sidestep != Vector2.Zero)
                {
                    comp.SidestepDir = sidestep;
                    comp.SidestepUntil = now + TimeSpan.FromSeconds(0.5);
                }

                return;
            }
        }

        // Initialize burst length scaled by distance (shorter deliberate taps at long range, longer bursts close/suppressive)
        if (comp.BurstLeft <= 0)
        {
            var minB = doctrine.BurstMin;
            var maxB = doctrine.BurstMax;
            if (!suppressiveOnly && targetDist > 12f && comp.TacticalRole != MarineRole.Gunner)
            {
                minB = 1;
                maxB = Math.Max(2, maxB - 1);
            }
            else if (suppressiveOnly && doctrine.PrefersSuppress)
            {
                minB = Math.Max(minB, 3);
                maxB = maxB + 2;
            }

            comp.BurstLeft = Math.Min(comp.MagAmmo, _random.Next(minB, maxB + 1));
            comp.ShotsInBurst = 0;

            if (suppressiveOnly && _random.Prob(0.45f))
                _director.TrySayTactical(uid, comp, TacticalCommsKind.Suppressing, rawTargetPos, now);
        }

        // Compute realistic ballistic aim point with target leading & skill/suppression error
        var aimPos = ComputeBallisticAimPoint(uid, comp, gun.Comp, pos, rawTargetPos, target, targetDist, suppression, suppressiveOnly);

        if (!Shoot(uid, gun, xform, aimPos, suppressiveOnly ? null : target))
            return;

        comp.MagAmmo = Math.Max(0, comp.MagAmmo - 1);
        comp.BurstLeft--;
        comp.ShotsInBurst++;
        if (!suppressiveOnly && target is { } firedAt)
        {
            if (comp.ZeroedTarget != firedAt)
            {
                comp.ZeroedTarget = firedAt;
                comp.ConsecutiveShotsOnTarget = 1;
            }
            else
            {
                comp.ConsecutiveShotsOnTarget++;
            }
        }

        // Slight cadence variance feels deeply human
        var gap = doctrine.ShotGap * MathHelper.Lerp(1.12f, 0.90f, comp.EffectiveSkill) + _random.NextFloat(0f, 0.07f);
        comp.NextShot = now + TimeSpan.FromSeconds(gap);

        if (comp.MagAmmo <= 0)
        {
            StartReload(uid, comp, now);
            return;
        }

        if (comp.BurstLeft <= 0)
        {
            // Longer pause when recovering recoil / high suppression / long range
            var pauseScale = MathHelper.Lerp(1.22f, 0.78f, comp.EffectiveSkill) + suppression * 0.45f;
            var pause = _random.NextFloat(doctrine.BurstPauseMin, doctrine.BurstPauseMax) * pauseScale;
            comp.BurstPauseUntil = now + TimeSpan.FromSeconds(pause);

            // If peeking out of cover, duck back cleanly after completing burst!
            if (comp.IsPeeking)
                comp.PeekUntil = now;
        }
    }

    private Vector2 ComputeBallisticAimPoint(
        EntityUid uid,
        MarineComponent comp,
        GunComponent gun,
        Vector2 pos,
        Vector2 targetPos,
        EntityUid? target,
        float dist,
        float suppression,
        bool suppressiveOnly)
    {
        var aim = targetPos;

        // 1. Modest human velocity leading (capped at 0.30 so sprinting between cover dodges bursts!)
        if (!suppressiveOnly && target != null && comp.TrackedTarget == target && comp.TrackedVel.LengthSquared() > 0.25f)
        {
            var projSpeed = gun.ProjectileSpeedModified > 5f ? gun.ProjectileSpeedModified : SharedGunSystem.ProjectileSpeed;
            var flightTime = MathF.Min(dist / projSpeed, 0.35f);
            var leadSkill = Math.Clamp(comp.EffectiveSkill * 0.32f * (1f - suppression * 0.6f), 0.10f, 0.30f);
            aim += comp.TrackedVel * (flightTime * leadSkill);
        }

        // 2. Realistic human warfare dispersion (suppression firefight, NOT laser aimbot!)
        var flinch = GetFlinch(uid);
        var still = GetStillTime(uid);
        var pain = GetPainIntensity(uid);

        var baseErrDeg = MathHelper.Lerp(9.5f, 4.5f, comp.EffectiveSkill);
        if (still >= 0.8f)
            baseErrDeg *= 0.68f;
        if (comp.TacticalProne)
            baseErrDeg *= 0.72f;

        // Heavy moving accuracy penalty: bots shooting on the run spray wildly!
        if (comp.MoveDir != Vector2.Zero && !comp.AimHoldStill)
            baseErrDeg += 5.0f;

        baseErrDeg += suppression * 7.5f + flinch * 6.5f + (pain / 100f) * 3.0f + comp.ShotsInBurst * 0.75f;

        if (_timing.CurTime < comp.ConcussedUntil)
            baseErrDeg += 14.0f;

        // Fair First-Two-Shots Warning against live players (crack past cover -> suppression tension, never instant cheese!)
        if (!suppressiveOnly && target is { } playerTarget && HasComp<ActorComponent>(playerTarget))
        {
            if (comp.ConsecutiveShotsOnTarget == 0)
                baseErrDeg += 4.5f;
            else if (comp.ConsecutiveShotsOnTarget == 1)
                baseErrDeg += 2.2f;
        }

        if (suppressiveOnly)
            baseErrDeg += comp.TacticalRole == MarineRole.Gunner ? 7.5f : 5.0f;

        var delta = aim - pos;
        var aimDist = delta.Length();
        if (aimDist > 0.5f)
        {
            aim = pos + Angle.FromDegrees(_random.NextFloat(-baseErrDeg, baseErrDeg)).RotateVec(delta);
        }

        return aim;
    }

    private bool TryFindSuppressPoint(EntityUid uid, MarineComponent comp, Vector2 pos, Vector2 enemyCoverPos, MapId map, out Vector2 firePoint)
    {
        firePoint = enemyCoverPos;

        // If direct line is already clear, suppress right there
        if (HasLineOfSightToPoint(uid, map, pos, enemyCoverPos))
        {
            // Check no friendly directly in line
            if (!AnyFriendlyInCone(uid, comp, pos, enemyCoverPos, map))
                return true;
            return false;
        }

        // Otherwise offset +-1.15m perpendicular to enemy cover so bullets zip right past their corner!
        var delta = enemyCoverPos - pos;
        var dist = delta.Length();
        if (dist < 1f)
            return false;

        var dir = delta / dist;
        var perp = new Vector2(-dir.Y, dir.X);

        for (var s = -1; s <= 1; s += 2)
        {
            var edge = enemyCoverPos + perp * (1.25f * s);
            if (HasLineOfSightToPoint(uid, map, pos, edge) && !AnyFriendlyInCone(uid, comp, pos, edge, map))
            {
                firePoint = edge;
                return true;
            }
        }

        return false;
    }

    private bool AnyFriendlyInCone(EntityUid self, MarineComponent comp, Vector2 from, Vector2 to, MapId map)
    {
        var delta = to - from;
        var dist = delta.Length();
        if (dist < 0.5f)
            return false;

        var dir = delta / dist;
        var perp = new Vector2(-dir.Y, dir.X);

        for (var i = -1; i <= 1; i++)
        {
            var ray = new CollisionRay(from + perp * (i * 0.45f), dir, ShotMask);
            foreach (var result in _physics.IntersectRay(map, ray, dist, self, false))
            {
                if (result.HitEntity == self)
                    continue;

                if (HasComp<MobStateComponent>(result.HitEntity) && !_mobState.IsDead(result.HitEntity) && !IsEnemy(comp, result.HitEntity))
                    return true;
            }
        }

        return false;
    }

    // =========================================================================
    // TACTICAL ORDNANCE (SMOKE, FRAG/SHRAPNEL, FLASHBANG)
    // =========================================================================

    private bool TryUseOrdnance(
        EntityUid uid,
        MarineComponent comp,
        MarineSquad? squad,
        Vector2 pos,
        MapId map,
        bool hasTarget,
        Vector2 targetPos,
        float targetDist,
        float suppression,
        TimeSpan now)
    {
        // 0. Immediate Player-Ordered Frag/Flash Execution (v4.0: zero smoke grenades thrown by bots!)
        if (comp.DirectPlayerOrder == PlayerCommandKind.Grenade && now < comp.DirectOrderUntil && (comp.FragsLeft > 0 || comp.FlashesLeft > 0))
        {
            var toOrder = comp.DirectOrderPos - pos;
            var d = toOrder.Length();
            if (d >= 1.5f)
            {
                var throwPos = pos + (toOrder / d) * Math.Clamp(d, 4.5f, 12.0f);
                var orderUseFlash = comp.FragsLeft <= 0;
                var orderProto = orderUseFlash ? "GrenadeFlashBang" : "GrenadeShrapnel";
                if (TryThrowGrenade(uid, comp, orderProto, pos, throwPos, map, requireNoFriendlies: true))
                {
                    if (orderUseFlash)
                        comp.FlashesLeft = Math.Max(0, comp.FlashesLeft - 1);
                    else
                        comp.FragsLeft = Math.Max(0, comp.FragsLeft - 1);

                    comp.NextGrenadeAt = now + TimeSpan.FromSeconds(12f);
                    comp.DirectPlayerOrder = PlayerCommandKind.None;
                    if (squad != null)
                        squad.LastFragAt = now;
                    _director.TrySayTactical(uid, comp, orderUseFlash ? TacticalCommsKind.ThrowFlash : TacticalCommsKind.ThrowFrag, throwPos, now);
                    return true;
                }
            }
        }

        // 1. Frag / Shrapnel Grenade & Flashbang (aggressive real-war flushing of cover / clusters — zero smoke!)
        if ((comp.FragsLeft <= 0 && comp.FlashesLeft <= 0) || now < comp.NextGrenadeAt)
            return false;

        if (squad != null && (now - squad.LastFragAt).TotalSeconds < 6.5)
            return false;

        // Identify valid grenade target: either dug-in enemy behind cover (LastKnown / MemPos) or visible MG/cluster
        Vector2? nadeTarget = null;
        var preferFlash = false;

        if (hasTarget && comp.Target is { } visTarget)
        {
            var isMg = TryComp<MarineComponent>(visTarget, out var vtm) && (vtm.Emplacement != null || vtm.TacticalRole == MarineRole.Gunner);
            var enemiesClustered = _director.CountEnemiesNear(comp.Team, targetPos, map, 3.8f, now, 5f) >= 2;
            var stationary = comp.TrackedVel.LengthSquared() < 1.2f;

            if ((isMg || enemiesClustered) && stationary && targetDist is >= 5.5f and <= 12.5f)
            {
                nadeTarget = targetPos;
                preferFlash = comp.TacticalRole is MarineRole.Breacher or MarineRole.Assault && !isMg && targetDist < 9.5f;
            }
        }
        else if (comp.LastKnown is { } hiddenPos && (now - comp.LastSeen).TotalSeconds is >= 1.2 and <= 6.5)
        {
            // Enemy ducked behind cover or inside a building — flush them out with frag or CQB flashbang!
            var d = (hiddenPos - pos).Length();
            if (d is >= 4.5f and <= 11.5f)
            {
                var enemyIndoors = IsRoofedAt(map, hiddenPos);
                nadeTarget = hiddenPos;
                preferFlash = comp.FlashesLeft > 0
                              && (comp.TacticalRole == MarineRole.Breacher || enemyIndoors || comp.FragsLeft == 0);
            }
        }

        if (nadeTarget is not { } gt)
            return false;

        var useFlash = preferFlash && comp.FlashesLeft > 0;
        var proto = useFlash ? "GrenadeFlashBang" : (comp.FragsLeft > 0 ? "GrenadeShrapnel" : "GrenadeFlashBang");
        if (!useFlash && comp.FragsLeft <= 0)
            useFlash = true;

        if (!TryThrowGrenade(uid, comp, proto, pos, gt, map, requireNoFriendlies: true))
            return false;

        if (useFlash)
            comp.FlashesLeft = Math.Max(0, comp.FlashesLeft - 1);
        else
            comp.FragsLeft = Math.Max(0, comp.FragsLeft - 1);

        comp.NextGrenadeAt = now + TimeSpan.FromSeconds(14f);
        if (squad != null)
            squad.LastFragAt = now;

        _director.TrySayTactical(uid, comp, useFlash ? TacticalCommsKind.ThrowFlash : TacticalCommsKind.ThrowFrag, gt, now);
        return true;
    }

    private bool TryThrowGrenade(
        EntityUid uid,
        MarineComponent comp,
        string protoId,
        Vector2 from,
        Vector2 to,
        MapId map,
        bool requireNoFriendlies)
    {
        var delta = to - from;
        var dist = delta.Length();
        if (dist < 3.5f || dist > 13.5f)
            return false;

        // Ensure clear throw corridor for at least the first ~80% so it doesn't bounce off a wall right back at our own face!
        var dir = delta / dist;
        if (Cast(null, map, from + dir * 0.4f, dir, MathF.Max(1.0f, dist - 1.2f), BlockMask, uid, out _, out _))
            return false;

        // STRICT Friendly-Fire Safety Check for Lethal / Flash grenades!
        if (requireNoFriendlies)
        {
            var coords = new MapCoordinates(to, map);
            foreach (var (mob, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, 6.0f, LookupFlags.Dynamic | LookupFlags.Uncontained))
            {
                if (_mobState.IsDead(mob))
                    continue;

                if (mob == uid || IsFriendly(comp, mob))
                    return false;

                // Also protect neutral civilians from South Marine frags
                if (comp.Team == "south" && TryComp<MarineComponent>(mob, out var mc) && mc.Passive)
                    return false;
            }
        }

        var xform = Transform(uid);
        var spawnCoords = xform.Coordinates.Offset(dir * 0.55f);
        var grenade = Spawn(protoId, spawnCoords);

        if (!_trigger.ActivateTimerTrigger(grenade, uid))
        {
            QueueDel(grenade);
            return false;
        }

        _transform.SetWorldRotation(uid, dir.ToWorldAngle());
        var throwSpeed = Math.Clamp(dist * 1.15f, 5.5f, 13.5f);
        _throwing.TryThrow(grenade, delta, throwSpeed, user: uid, compensateFriction: true, recoil: false);
        return true;
    }

    // =========================================================================
    // LIVE HAZARD EVASION (GRENADES, AIRSTRIKES, FLARES, ACV-30, REACTOR!)
    // =========================================================================

    private bool CheckAndEvadeHazards(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        if (!_director.TryGetImmediateHazard(pos, map, out var hazard))
        {
            if (comp.EvadeUntil != TimeSpan.Zero && now >= comp.EvadeUntil)
            {
                comp.EvadeGoal = null;
                comp.EvadeUntil = TimeSpan.Zero;
            }

            return false;
        }

        // Open sandbag MG gunners dynamically vault OUT of the sandbag nest to evade lethal grenades/mortars/rockets!
        if (comp.Static)
        {
            if (hazard.Kind == TacticalHazardKind.Vehicle)
                return false;

            var awayFromBlast = pos - hazard.Position;
            var baseVaultDir = awayFromBlast.LengthSquared() > 0.01f
                ? Vector2.Normalize(awayFromBlast)
                : Angle.FromDegrees(_random.NextFloat(0f, 360f)).ToWorldVec();

            Vector2? vaultPos = null;
            var vaultAngles = new[] { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };
            for (var i = 0; i < vaultAngles.Length; i++)
            {
                var dir = Angle.FromDegrees(vaultAngles[i]).RotateVec(baseVaultDir);
                var cand = pos + dir * 2.35f;
                var box = Box2.CenteredAround(cand, new Vector2(0.55f, 0.55f));
                if (!_physics.GetCollidingEntities(map, in box).Any())
                {
                    vaultPos = cand;
                    break;
                }
            }

            if (vaultPos is not { } vp)
                return false;

            _transform.SetWorldPosition(uid, vp);
            pos = vp;
            comp.Static = false;
            comp.BailedFromMg = true;
            comp.OriginalMgPos ??= comp.Emplacement is { } emp && Exists(emp) ? _transform.GetWorldPosition(emp) : pos;
            comp.ReturnToMgAt = now + TimeSpan.FromSeconds(5.5);
            _director.TrySayTactical(uid, comp, TacticalCommsKind.MgEvade, hazard.Position, now, urgent: true);
        }

        // Immediately stand up and sprint away!
        ExitProne(uid, comp, now, force: true);
        StopBuddyDrag(uid, comp);
        comp.TacticalMode = MarineTacticalMode.EvadeHazard;
        comp.Running = true;
        comp.AimHoldStill = false;
        comp.BuildAt = null;
        comp.SelfAidUntil = TimeSpan.Zero;

        var commKind = hazard.Kind switch
        {
            TacticalHazardKind.Grenade => TacticalCommsKind.HazardGrenade,
            TacticalHazardKind.Mortar => TacticalCommsKind.HazardMortar,
            TacticalHazardKind.Rocket or TacticalHazardKind.Flare => TacticalCommsKind.HazardStrike,
            TacticalHazardKind.Vehicle => TacticalCommsKind.HazardVehicle,
            TacticalHazardKind.Reactor => TacticalCommsKind.HazardReactor,
            _ => TacticalCommsKind.HazardGrenade,
        };
        _director.TrySayTactical(uid, comp, commKind, hazard.Position, now, urgent: true);

        // Compute optimal escape vector away from hazard (perpendicular for moving vehicles!)
        Vector2 escapeDir;
        if (hazard.Kind == TacticalHazardKind.Vehicle && hazard.Velocity.LengthSquared() > 0.05f)
        {
            var fwd = Vector2.Normalize(hazard.Velocity);
            var side = new Vector2(-fwd.Y, fwd.X);
            var sideSign = Vector2.Dot(pos - hazard.Position, side) >= 0f ? 1f : -1f;
            escapeDir = side * sideSign;
        }
        else
        {
            var away = pos - hazard.Position;
            escapeDir = away.LengthSquared() > 0.01f
                ? Vector2.Normalize(away)
                : Angle.FromDegrees(_random.NextFloat(0f, 360f)).ToWorldVec();
        }

        // Pick the clearest unobstructed escape ray (with indoor shelter bonus against mortars/rockets!)
        var bestDir = escapeDir;
        var bestScore = float.MinValue;
        var seekRoof = hazard.Kind is TacticalHazardKind.Mortar or TacticalHazardKind.Rocket or TacticalHazardKind.Flare;
        var escapeAngles = new[] { 0f, 30f, -30f, 60f, -60f, 95f, -95f };
        for (var i = 0; i < escapeAngles.Length; i++)
        {
            var candDir = Angle.FromDegrees(escapeAngles[i]).RotateVec(escapeDir);
            var clear = Probe(map, pos, candDir, 6f, uid, out var d, out _) ? d : 6f;
            var score = clear;
            if (seekRoof && clear >= 3.5f && IsRoofedAt(map, pos + candDir * MathF.Min(clear - 0.5f, 4.5f)))
                score += 2.2f;

            if (score > bestScore)
            {
                bestScore = score;
                bestDir = candDir;
            }
        }

        var escapeGoal = pos + bestDir * MathF.Max(hazard.Radius + 3.5f, 8f);
        comp.EvadeGoal = escapeGoal;
        comp.EvadeUntil = now + TimeSpan.FromSeconds(1.2);

        var sep = GetSeparation(uid, comp, pos, map) * 0.4f;
        Steer(uid, comp, pos, escapeGoal, sep, map, now);
        if (comp.MoveDir != Vector2.Zero)
            _transform.SetWorldRotation(uid, comp.MoveDir.ToWorldAngle());

        return true;
    }

    private bool Shoot(EntityUid uid, Entity<GunComponent> gun, TransformComponent xform, Vector2 at, EntityUid? target)
    {
        if (!_gun.CanShoot(gun.Comp))
            return false;

        EntityCoordinates coords;
        if (_maps.TryFindGridAt(xform.MapID, at, out var gridUid, out var grid))
            coords = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, at));
        else if (xform.MapUid is { } mapUid)
            coords = new EntityCoordinates(mapUid, at);
        else
            return false;

        return _gun.AttemptShoot(uid, gun, coords, target);
    }
}

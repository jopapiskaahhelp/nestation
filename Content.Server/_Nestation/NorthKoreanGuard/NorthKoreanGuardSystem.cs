// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server._Nestation.Firefight;
using Content.Server._Nestation.Marines;
using Content.Server.Chat.Systems;
using Content.Shared._NeStation.Marine;
using Content.Shared.Access.Systems;
using Content.Shared.Body.Systems;
using Content.Shared.Chat;
using Content.Shared.Chemistry.Components;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.SSDIndicator;
using Content.Shared.Standing;
using Content.Shared.Throwing;
using Content.Shared.Trigger.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.NorthKoreanGuard;

public sealed partial class NorthKoreanGuardSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private SharedIdCardSystem _idCard = default!;
    [Dependency] private IComponentFactory _compFactory = default!;
    [Dependency] private MarineTacticalDirectorSystem _director = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private BloodstreamSystem _bloodstream = default!;
    [Dependency] private SharedDoorSystem _door = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private TriggerSystem _trigger = default!;
    [Dependency] private SharedRoofSystem _roof = default!;

    private const int BlockMask = (int) CollisionGroup.MobMask;
    private const int ShotMask = (int) CollisionGroup.BulletImpassable;

    private const float ScanInterval = 0.22f;
    private const float ArriveDistance = 0.35f;
    private const float Lookahead = 2.4f;

    private static readonly float[] FanAngles = { 0f, 25f, -25f, 55f, -55f, 90f, -90f, 135f, -135f };
    private static readonly SoundPathSpecifier MagOutSound = new("/Audio/Weapons/Guns/MagOut/ltrifle_magout.ogg");
    private static readonly SoundPathSpecifier MagInSound = new("/Audio/Weapons/Guns/MagIn/ltrifle_magin.ogg");
    private static readonly SoundPathSpecifier BandageStartSound = new("/Audio/Items/Medical/brutepack_begin.ogg");
    private static readonly SoundPathSpecifier BandageDoneSound = new("/Audio/Items/Medical/brutepack_end.ogg");

    public override void Initialize()
    {
        base.Initialize();

        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
        SubscribeLocalEvent<NorthKoreanGuardComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NorthKoreanGuardComponent, DamageChangedEvent>(OnGuardDamaged);
        SubscribeLocalEvent<NorthKoreanGuardComponent, MobStateChangedEvent>(OnGuardStateChanged);
        SubscribeLocalEvent<NorthKoreanGuardFortificationComponent, PreventCollideEvent>(OnFortificationPreventCollide);
    }

    private void OnMapInit(Entity<NorthKoreanGuardComponent> ent, ref MapInitEvent args)
    {
        RemComp<SSDIndicatorComponent>(ent);
        RemComp<SatiationComponent>(ent);
        RemComp<SatiationDamageComponent>(ent);
        RemComp<SatiationSpeedModifierComponent>(ent);
        RemComp<SatiationCounterAlertComponent>(ent);

        ent.Comp.PostCoords = Transform(ent).Coordinates;
        ent.Comp.PostAngle = _transform.GetWorldRotation(ent);
        ent.Comp.HasPost = true;
        ent.Comp.State = NorthKoreanGuardState.Post;
        ent.Comp.MagAmmo = ent.Comp.MagSize;
        ent.Comp.MedsLeft = ent.Comp.MedCharges;
        ent.Comp.FragsLeft = ent.Comp.FragGrenades;
        ent.Comp.NextScan = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0f, ScanInterval));
        ent.Comp.NextSectorScan = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(2f, 5f));
        ent.Comp.LastPos = _transform.GetWorldPosition(ent);

        EnsureGun(ent, ent.Comp);
    }

    private void OnGuardStateChanged(EntityUid uid, NorthKoreanGuardComponent comp, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            _director.ReleaseCover(uid);
    }

    private void OnGuardDamaged(EntityUid uid, NorthKoreanGuardComponent comp, DamageChangedEvent args)
    {
        if (!args.DamageIncreased || !_mobState.IsAlive(uid))
            return;

        var now = _timing.CurTime;
        comp.LastDamaged = now;
        comp.LastDanger = now;

        if (args.Origin is not { } attacker || attacker == uid || !Exists(attacker))
            return;

        // Immediately treat attacker as hostile and call nearby guards & North Korean troops!
        if (!comp.Provocations.TryGetValue(attacker, out var record))
        {
            record = new NorthKoreanGuardProvocation();
            comp.Provocations[attacker] = record;
        }

        record.Hostile = true;
        record.LastNear = now;

        var attackerXform = Transform(attacker);
        if (attackerXform.MapID == Transform(uid).MapID)
        {
            var attackerPos = _transform.GetWorldPosition(attackerXform);
            comp.LastKnownThreat = attackerPos;
            comp.LastSeenThreat = now;

            var vel = TryComp<PhysicsComponent>(attacker, out var body) ? body.LinearVelocity : Vector2.Zero;
            _director.ReportContact("north", uid, attacker, attackerPos, vel, attackerXform.MapID, 18f, now);
            CallBackup(uid, comp, attacker, attackerPos, attackerXform.MapID, now);

            if (comp.State is NorthKoreanGuardState.Post or NorthKoreanGuardState.Return)
            {
                if (IsMarine(attacker))
                    BeginMarineFight(uid, comp, _transform.GetWorldPosition(uid), attackerXform.MapID, attackerPos);
                else
                {
                    SetCombat(uid, true);
                    comp.State = NorthKoreanGuardState.Fight;
                }
            }
        }
    }

    private void OnFortificationPreventCollide(Entity<NorthKoreanGuardFortificationComponent> ent, ref PreventCollideEvent args)
    {
        if (TryComp<ProjectileComponent>(args.OtherEntity, out var projectile))
        {
            // Allow the guard and any nearby North Korean ally behind the fortification to fire cleanly over it
            if (projectile.Shooter == ent.Comp.Guard
                || (projectile.Shooter is { } shooter && HasComp<NorthKoreanGuardComponent>(shooter)))
            {
                args.Cancelled = true;
            }
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Replace all static scripted guards with live tactical wartime North Korean soldiers!
        var toConvert = new List<(EntityUid Uid, EntityCoordinates Coords)>();
        var convertQuery = EntityQueryEnumerator<NorthKoreanGuardComponent, TransformComponent>();
        while (convertQuery.MoveNext(out var uid, out _, out var xform))
        {
            if (HasComp<ActorComponent>(uid))
                continue;

            toConvert.Add((uid, xform.Coordinates));
        }

        for (var i = 0; i < toConvert.Count; i++)
        {
            var (guardUid, coords) = toConvert[i];
            if (!Exists(guardUid))
                continue;

            var soldier = Spawn("MobNorthKoreanSoldier", coords);
            if (TryComp<MarineComponent>(soldier, out var mComp))
                mComp.Alertness = 0.8f;

            QueueDel(guardUid);
        }

        if (toConvert.Count > 0)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<NorthKoreanGuardComponent, TransformComponent, InputMoverComponent>();

        while (query.MoveNext(out var uid, out var comp, out var xform, out var mover))
        {
            if (!_mobState.IsAlive(uid))
            {
                comp.MoveDir = Vector2.Zero;
                ApplyMovement(uid, comp, mover);
                continue;
            }

            if (now >= comp.NextScan)
            {
                comp.NextScan = now + TimeSpan.FromSeconds(ScanInterval);
                Scan(uid, comp, xform, now);
            }

            Act(uid, comp, xform, now);
            ApplyMovement(uid, comp, mover);
        }
    }

    private void ApplyMovement(EntityUid uid, NorthKoreanGuardComponent comp, InputMoverComponent mover)
    {
        var input = comp.MoveDir;
        if (input != Vector2.Zero)
            input = (-_mover.GetParentGridAngle(mover)).RotateVec(input);

        var sprint = comp.Running && !comp.TacticalProne;
        mover.CurTickWalkMovement = sprint ? Vector2.Zero : input;
        mover.CurTickSprintMovement = sprint ? input : Vector2.Zero;
        mover.LastInputTick = _timing.CurTick;
        mover.LastInputSubTick = ushort.MaxValue;

        var moving = comp.MoveDir != Vector2.Zero;
        if (moving == comp.WasMoving)
            return;

        comp.WasMoving = moving;
        var ev = new SpriteMoveEvent(moving);
        RaiseLocalEvent(uid, ref ev);
    }

    private void CallBackup(EntityUid uid, NorthKoreanGuardComponent comp, EntityUid threat, Vector2 threatPos, MapId map, TimeSpan now)
    {
        if (now < comp.NextBackupCall)
            return;

        comp.NextBackupCall = now + TimeSpan.FromSeconds(10f);
        _director.TrySayGuardTactical(uid, TacticalCommsKind.GuardBackup, threatPos, now);

        var coords = new MapCoordinates(_transform.GetWorldPosition(uid), map);
        foreach (var (otherGuard, otherComp) in _lookup.GetEntitiesInRange<NorthKoreanGuardComponent>(coords, 18f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (otherGuard == uid || !_mobState.IsAlive(otherGuard))
                continue;

            otherComp.LastDanger = now;
            otherComp.LastKnownThreat = threatPos;
            otherComp.LastSeenThreat = now;

            if (!otherComp.Provocations.TryGetValue(threat, out var rec))
            {
                rec = new NorthKoreanGuardProvocation();
                otherComp.Provocations[threat] = rec;
            }

            rec.Hostile = true;
            rec.LastNear = now;

            if (otherComp.State is NorthKoreanGuardState.Post or NorthKoreanGuardState.Return)
            {
                SetCombat(otherGuard, true);
                otherComp.State = NorthKoreanGuardState.Fight;
            }
        }
    }

    private bool IsSmokeBetween(Vector2 from, Vector2 to, MapId map)
    {
        var delta = to - from;
        var dist = delta.Length();
        if (dist < 3f)
            return false;

        var dir = delta / dist;
        for (var d = 1.6f; d < dist - 1f; d += 2.4f)
        {
            foreach (var _ in _lookup.GetEntitiesInRange<SmokeComponent>(new MapCoordinates(from + dir * d, map), 1.35f, LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Uncontained))
                return true;
        }

        return false;
    }

    private void Scan(EntityUid uid, NorthKoreanGuardComponent comp, TransformComponent xform, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(xform);
        var map = xform.MapID;
        var coords = new MapCoordinates(pos, map);
        var flags = LookupFlags.Dynamic | LookupFlags.Uncontained;

        EntityUid? marine = null;
        var marineDist = float.MaxValue;
        EntityUid? hostile = null;
        var hostileDist = float.MaxValue;
        var near = new HashSet<EntityUid>();

        foreach (var (ent, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, comp.ThreatRange, flags))
        {
            if (ent == uid || HasComp<NorthKoreanGuardComponent>(ent))
                continue;

            if (TryComp<MarineComponent>(ent, out var npc) && !HasComp<ActorComponent>(ent) && npc.Team != "south")
                continue;

            if (!_mobState.IsAlive(ent) || !IsHumanoid(ent))
                continue;

            var entPos = _transform.GetWorldPosition(ent);
            var dist = (entPos - pos).Length();

            if (IsMarine(ent))
            {
                if (dist < marineDist && _examine.InRangeUnOccluded(uid, ent, comp.ThreatRange))
                {
                    if (IsSmokeBetween(pos, entPos, map))
                    {
                        // Remember enemy vanishing into smoke so the guard can lay suppressive bursts through the screen!
                        if ((now - comp.LastSeenThreat).TotalSeconds < 5.0 || comp.Target == ent)
                        {
                            comp.LastKnownThreat = entPos;
                            comp.LastSeenThreat = now;
                            comp.SuppressUntil = now + TimeSpan.FromSeconds(3.5);
                            comp.SmokeBlindTarget = true;
                        }
                    }
                    else
                    {
                        marine = ent;
                        marineDist = dist;
                    }
                }

                continue;
            }

            if (dist <= comp.ClearRange)
            {
                near.Add(ent);
                Provoke(uid, comp, ent, dist, now);
            }

            if (!comp.Provocations.TryGetValue(ent, out var record) || !record.Hostile)
                continue;

            if (dist >= hostileDist || IsSmokeBetween(pos, entPos, map) || !_examine.InRangeUnOccluded(uid, ent, comp.ThreatRange))
                continue;

            hostile = ent;
            hostileDist = dist;
            record.LastNear = now;
        }

        List<EntityUid>? drop = null;
        foreach (var (ent, record) in comp.Provocations)
        {
            if (!Exists(ent) || !_mobState.IsAlive(ent))
            {
                drop ??= new List<EntityUid>();
                drop.Add(ent);
                continue;
            }

            if (near.Contains(ent))
                continue;

            record.InZone = false;

            if (now - record.LastNear > TimeSpan.FromSeconds(comp.ForgetAfter))
            {
                drop ??= new List<EntityUid>();
                drop.Add(ent);
            }
        }

        if (drop != null)
        {
            foreach (var ent in drop)
                comp.Provocations.Remove(ent);
        }

        var wasMarine = comp.FightingMarine;
        comp.FightingMarine = marine != null;

        if (marine is { } marineTarget)
        {
            var tPos = _transform.GetWorldPosition(marineTarget);
            comp.Target = marineTarget;
            comp.SmokeBlindTarget = false;
            comp.LastDanger = now;
            comp.LastKnownThreat = tPos;
            comp.LastSeenThreat = now;
            if (TryComp<PhysicsComponent>(marineTarget, out var tb))
                comp.TrackedVel = Vector2.Lerp(comp.TrackedVel, tb.LinearVelocity, 0.5f);

            _director.ReportContact("north", uid, marineTarget, tPos, comp.TrackedVel, map, 15f, now);

            if (comp.State is NorthKoreanGuardState.Post or NorthKoreanGuardState.Return
                || (comp.State == NorthKoreanGuardState.Fight && !wasMarine))
            {
                CallBackup(uid, comp, marineTarget, tPos, map, now);
                BeginMarineFight(uid, comp, pos, map, tPos);
            }

            return;
        }

        if (hostile is { } hostileTarget)
        {
            var tPos = _transform.GetWorldPosition(hostileTarget);
            comp.Target = hostileTarget;
            comp.LastDanger = now;
            comp.LastKnownThreat = tPos;
            comp.LastSeenThreat = now;
            if (TryComp<PhysicsComponent>(hostileTarget, out var tb))
                comp.TrackedVel = Vector2.Lerp(comp.TrackedVel, tb.LinearVelocity, 0.5f);

            _director.ReportContact("north", uid, hostileTarget, tPos, comp.TrackedVel, map, 14f, now);

            if (comp.State is NorthKoreanGuardState.Post or NorthKoreanGuardState.Return)
            {
                SetCombat(uid, true);
                comp.State = NorthKoreanGuardState.Fight;
                CallBackup(uid, comp, hostileTarget, tPos, map, now);
            }

            return;
        }

        comp.Target = null;

        // Check acoustic alerts & Reactor threat near the guard's post (guards snap alert toward nearby gunfire / breach!)
        if (_director.TryGetNearestHostileSound("north", pos, map, 22f, 3.5f, now, out var sound))
        {
            comp.LastDanger = now;
            comp.LastKnownThreat = sound.Position;
            comp.LastSeenThreat = now;
        }
        else if (_director.TryGetReactorState(out var rPos, out var rMap, out _, out var underThreat)
                 && underThreat && rMap == map && (rPos - pos).Length() < 26f)
        {
            comp.LastDanger = now;
            if (comp.State == NorthKoreanGuardState.Post)
                SetCombat(uid, true);

            if (_director.GetNearestContact("north", pos, map, 28f, 8f, now) is { } rContact)
            {
                comp.LastKnownThreat = rContact.Position;
                comp.LastSeenThreat = now;
            }
        }

        if (comp.State is NorthKoreanGuardState.Build or NorthKoreanGuardState.Fight or NorthKoreanGuardState.Cover
            && now - comp.LastDanger >= TimeSpan.FromSeconds(comp.CalmDownTime))
        {
            comp.Building = false;
            comp.CoverPos = null;
            comp.PeekPos = null;
            comp.IsPeeking = false;
            _director.ReleaseCover(uid);
            ExitProne(uid, comp, force: true);
            comp.State = NorthKoreanGuardState.Return;
        }
    }

    private void Provoke(EntityUid uid, NorthKoreanGuardComponent comp, EntityUid target, float dist, TimeSpan now)
    {
        if (!comp.Provocations.TryGetValue(target, out var record))
        {
            record = new NorthKoreanGuardProvocation();
            comp.Provocations[target] = record;
        }

        record.LastNear = now;

        if (record.Hostile)
            return;

        if (dist <= comp.WarnRange)
        {
            if (!record.Warned)
            {
                record.Warned = true;
                record.InZone = true;
                record.Approaches = 1;
                record.WarnedAt = now;
                _chat.TrySendInGameICMessage(uid, Loc.GetString(comp.WarnMessage), InGameICChatType.Speak, false);
                return;
            }

            if (!record.InZone)
            {
                record.InZone = true;
                record.Approaches++;
            }

            if (record.Approaches >= comp.MaxApproaches || now - record.WarnedAt >= TimeSpan.FromSeconds(comp.WarnGrace))
                record.Hostile = true;

            return;
        }

        record.InZone = false;

        if (record.Warned && now - record.WarnedAt >= TimeSpan.FromSeconds(comp.LoiterLimit))
            record.Hostile = true;
    }

    private bool IsHumanoid(EntityUid uid)
    {
        if (!_compFactory.TryGetRegistration("HumanoidAppearance", out var registration))
            return true;

        return HasComp(uid, registration.Type);
    }

    private bool IsMarine(EntityUid uid)
    {
        if (TryComp<MarineComponent>(uid, out var marine))
            return marine.Team == "south";

        return _idCard.TryFindIdCard(uid, out var card) && HasComp<MarineIdCardComponent>(card.Owner);
    }

    private float DamageFraction(EntityUid uid)
    {
        if (!TryComp<DamageableComponent>(uid, out var damageable)
            || !_thresholds.TryGetThresholdForState(uid, MobState.Critical, out var critical)
            || critical.Value <= FixedPoint2.Zero)
        {
            return 0f;
        }

        return _damageable.GetPositiveDamage((uid, damageable)).GetTotal().Float() / critical.Value.Float();
    }

    private float GetSuppression(EntityUid uid)
    {
        return TryComp<FirefightComponent>(uid, out var ff) ? ff.Suppression : 0f;
    }

    private void EnterProne(EntityUid uid, NorthKoreanGuardComponent comp, TimeSpan now, float duration)
    {
        if (comp.TacticalProne)
            return;

        if (_standing.Down(uid, playSound: false, dropHeldItems: false))
        {
            comp.TacticalProne = true;
            comp.ProneUntil = now + TimeSpan.FromSeconds(duration);
        }
    }

    private void ExitProne(EntityUid uid, NorthKoreanGuardComponent comp, bool force = false)
    {
        if (!comp.TacticalProne && !_standing.IsDown(uid))
            return;

        if (!force && _timing.CurTime < comp.ProneUntil)
            return;

        _standing.Stand(uid);
        comp.TacticalProne = false;
    }

    private void UpdateReload(EntityUid uid, NorthKoreanGuardComponent comp, TimeSpan now)
    {
        if (comp.ReloadUntil == TimeSpan.Zero)
            return;

        if (now < comp.ReloadUntil)
            return;

        comp.ReloadUntil = TimeSpan.Zero;
        comp.MagAmmo = comp.MagSize;
        _audio.PlayPvs(MagInSound, uid, AudioParams.Default.WithVolume(-2f));
    }

    private void StartReload(EntityUid uid, NorthKoreanGuardComponent comp, TimeSpan now)
    {
        if (comp.ReloadUntil != TimeSpan.Zero)
            return;

        comp.ReloadUntil = now + TimeSpan.FromSeconds(comp.ReloadTime);
        comp.BurstLeft = 0;
        _audio.PlayPvs(MagOutSound, uid, AudioParams.Default.WithVolume(-2f));
        _director.TrySayGuardTactical(uid, TacticalCommsKind.Reloading, null, now);
    }

    private void BeginMarineFight(EntityUid uid, NorthKoreanGuardComponent comp, Vector2 pos, MapId map, Vector2 threatPos)
    {
        SetCombat(uid, true);
        comp.Building = false;
        comp.StuckCount = 0;

        if (comp.NestFire == null && !TryPlanNest(uid, comp, pos, map, threatPos))
        {
            comp.State = NorthKoreanGuardState.Fight;
            return;
        }

        comp.State = NorthKoreanGuardState.Build;
    }

    private bool TryPlanNest(EntityUid uid, NorthKoreanGuardComponent comp, Vector2 pos, MapId map, Vector2 threatPos)
    {
        var origin = PostWorld(comp, pos);
        var toThreat = threatPos - origin;
        var forward = MathF.Abs(toThreat.X) >= MathF.Abs(toThreat.Y)
            ? new Vector2(MathF.Sign(toThreat.X), 0f)
            : new Vector2(0f, MathF.Sign(toThreat.Y));

        if (forward == Vector2.Zero)
            forward = new Vector2(0f, -1f);

        var side = new Vector2(-forward.Y, forward.X);
        var step = MathF.Max(1f, comp.FortifyDistance - 1f);
        var firePos = origin + forward * step;

        if (!TrySnap(map, firePos, out var fireCoords))
            return false;

        var fireWorld = ToWorld(fireCoords);
        var path = fireWorld - origin;
        var pathLen = path.Length();

        if (pathLen > 0.1f && Cast(map, origin, path / pathLen, pathLen, uid))
            return false;

        var front = fireWorld + forward;
        var candidates = new[]
        {
            front,
            front + side,
            front - side,
            fireWorld + side,
            fireWorld - side,
        };

        var slots = new List<EntityCoordinates>();
        foreach (var candidate in candidates)
        {
            if (!TrySnap(map, candidate, out var slot))
                continue;

            var slotWorld = ToWorld(slot);
            var delta = slotWorld - fireWorld;
            var len = delta.Length();

            if (len > 0.5f && Cast(map, fireWorld, delta / len, len - 0.3f, uid))
                continue;

            slots.Add(slot);
        }

        if (slots.Count == 0)
            return false;

        comp.NestFire = fireCoords;
        comp.NestSlots = slots;
        comp.NestBuilt = new List<EntityUid?>();
        foreach (var _ in slots)
            comp.NestBuilt.Add(null);

        return true;
    }

    private bool TrySnap(MapId map, Vector2 world, out EntityCoordinates coords)
    {
        coords = default;

        if (!_maps.TryFindGridAt(map, world, out var gridUid, out var grid))
            return false;

        var local = _maps.WorldToLocal(gridUid, grid, world);
        var size = grid.TileSize;
        var snapped = new Vector2(
            MathF.Floor(local.X / size) * size + size / 2f,
            MathF.Floor(local.Y / size) * size + size / 2f);

        coords = new EntityCoordinates(gridUid, snapped);
        return true;
    }

    private Vector2 ToWorld(EntityCoordinates coords) => _transform.ToMapCoordinates(coords).Position;

    private Vector2 PostWorld(NorthKoreanGuardComponent comp, Vector2 fallback) => comp.HasPost ? ToWorld(comp.PostCoords) : fallback;

    private Vector2 HoldPosition(NorthKoreanGuardComponent comp, Vector2 fallback)
    {
        if (comp.FightingMarine && comp.NestFire is { } fire)
            return ToWorld(fire);

        return PostWorld(comp, fallback);
    }

    private bool HasMissingSlots(NorthKoreanGuardComponent comp)
    {
        foreach (var built in comp.NestBuilt)
        {
            if (built is not { } ent || !Exists(ent))
                return true;
        }

        return false;
    }

    private void BuildNest(EntityUid uid, NorthKoreanGuardComponent comp)
    {
        for (var i = 0; i < comp.NestSlots.Count; i++)
        {
            if (comp.NestBuilt[i] is { } existing && Exists(existing))
                continue;

            var barricade = Spawn(comp.FortificationProto, comp.NestSlots[i]);
            EnsureComp<NorthKoreanGuardFortificationComponent>(barricade).Guard = uid;
            comp.NestBuilt[i] = barricade;
        }
    }

    private void Act(EntityUid uid, NorthKoreanGuardComponent comp, TransformComponent xform, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(xform);
        var map = xform.MapID;
        comp.MoveDir = Vector2.Zero;
        comp.Running = true;

        UpdateReload(uid, comp, now);

        // 1. TOP PRIORITY: Evade grenades, rockets, support flares, ACV-30 crush, or reactor meltdown!
        if (_director.TryGetImmediateHazard(pos, map, out var hazard))
        {
            ExitProne(uid, comp, force: true);
            comp.Building = false;
            comp.SelfAidUntil = TimeSpan.Zero;
            comp.State = NorthKoreanGuardState.Evade;

            var comm = hazard.Kind switch
            {
                TacticalHazardKind.Reactor => TacticalCommsKind.HazardReactor,
                TacticalHazardKind.Mortar => TacticalCommsKind.HazardMortar,
                TacticalHazardKind.Rocket or TacticalHazardKind.Flare => TacticalCommsKind.HazardStrike,
                TacticalHazardKind.Vehicle => TacticalCommsKind.HazardVehicle,
                _ => TacticalCommsKind.HazardGrenade,
            };
            _director.TrySayGuardTactical(uid, comm, hazard.Position, now, urgent: true);

            var away = pos - hazard.Position;
            var escapeDir = away.LengthSquared() > 0.01f ? Vector2.Normalize(away) : new Vector2(0f, -1f);
            Steer(uid, comp, pos, pos + escapeDir * (hazard.Radius + 4f), map, now);
            return;
        }

        if (comp.State == NorthKoreanGuardState.Evade)
            comp.State = comp.Target != null ? NorthKoreanGuardState.Fight : NorthKoreanGuardState.Return;

        // 2. Self-bandaging when wounded behind cover/barricade
        if (comp.SelfAidUntil != TimeSpan.Zero)
        {
            if (now >= comp.SelfAidUntil)
            {
                comp.SelfAidUntil = TimeSpan.Zero;
                comp.MedsLeft = Math.Max(0, comp.MedsLeft - 1);
                comp.NextSelfAidAt = now + TimeSpan.FromSeconds(16f);
                ApplySelfHeal(uid);
                _audio.PlayPvs(BandageDoneSound, uid, AudioParams.Default.WithVolume(-2f));
            }
            else
            {
                return;
            }
        }
        else if (comp.MedsLeft > 0 && now >= comp.NextSelfAidAt && DamageFraction(uid) >= 0.45f
                 && (comp.Target == null || (now - comp.LastDamaged).TotalSeconds > 1.2))
        {
            comp.SelfAidUntil = now + TimeSpan.FromSeconds(2.6f);
            EnterProne(uid, comp, now, 2.6f);
            _audio.PlayPvs(BandageStartSound, uid, AudioParams.Default.WithVolume(-2f));
            _popup.PopupEntity(Loc.GetString("marine-self-aid"), uid, PopupType.Small);
            _director.TrySayGuardTactical(uid, TacticalCommsKind.WoundedSelf, null, now);
            return;
        }

        switch (comp.State)
        {
            case NorthKoreanGuardState.Post:
                ActPost(uid, comp, pos, map, now);
                break;
            case NorthKoreanGuardState.Build:
                ActBuild(uid, comp, pos, map, now);
                break;
            case NorthKoreanGuardState.Fight:
            case NorthKoreanGuardState.Cover:
                ActFight(uid, comp, xform, pos, map, now);
                break;
            case NorthKoreanGuardState.Return:
                ActReturn(uid, comp, pos, map, now);
                break;
        }
    }

    private void ApplySelfHeal(EntityUid uid)
    {
        if (!TryComp<DamageableComponent>(uid, out var damageable))
            return;

        var heal = new DamageSpecifier();
        heal.DamageDict["Blunt"] = FixedPoint2.New(-12f);
        heal.DamageDict["Piercing"] = FixedPoint2.New(-18f);
        heal.DamageDict["Slash"] = FixedPoint2.New(-12f);
        _damageable.TryChangeDamage((uid, damageable), heal, ignoreResistances: true, interruptsDoAfters: false);
        _bloodstream.TryModifyBleedAmount(uid, -10f);
    }

    private void ActPost(EntityUid uid, NorthKoreanGuardComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        ExitProne(uid, comp, force: true);
        var post = PostWorld(comp, pos);

        if ((post - pos).Length() > ArriveDistance)
        {
            comp.Running = false;
            Steer(uid, comp, pos, post, map, now);
            return;
        }

        comp.StuckCount = 0;

        // If guard heard nearby gunfire, watch toward the sound; otherwise scan post sector naturally
        if (comp.LastKnownThreat is { } soundPos && (now - comp.LastSeenThreat).TotalSeconds < 8.0)
        {
            var look = soundPos - pos;
            if (look.LengthSquared() > 0.01f)
                _transform.SetWorldRotation(uid, look.ToWorldAngle());
            return;
        }

        if (now >= comp.NextSectorScan)
        {
            comp.NextSectorScan = now + TimeSpan.FromSeconds(_random.NextFloat(3f, 6f));
            var sweep = Angle.FromDegrees(_random.NextFloat(-35f, 35f));
            _transform.SetWorldRotation(uid, comp.PostAngle + sweep);
        }
    }

    private void ActBuild(EntityUid uid, NorthKoreanGuardComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        ExitProne(uid, comp, force: true);
        if (comp.NestFire is not { } fire)
        {
            comp.State = NorthKoreanGuardState.Fight;
            return;
        }

        var firePos = ToWorld(fire);
        if ((firePos - pos).Length() > ArriveDistance)
        {
            if (Steer(uid, comp, pos, firePos, map, now))
            {
                comp.NestFire = null;
                comp.NestSlots.Clear();
                comp.NestBuilt.Clear();
                comp.StuckCount = 0;
                comp.State = NorthKoreanGuardState.Fight;
            }

            return;
        }

        if (!HasMissingSlots(comp))
        {
            comp.Building = false;
            comp.State = NorthKoreanGuardState.Fight;
            return;
        }

        if (!comp.Building)
        {
            comp.Building = true;
            comp.BuildDoneAt = now + TimeSpan.FromSeconds(comp.BuildTime);
            return;
        }

        if (now < comp.BuildDoneAt)
            return;

        BuildNest(uid, comp);
        comp.Building = false;
        comp.State = NorthKoreanGuardState.Fight;
    }

    private void ActFight(EntityUid uid, NorthKoreanGuardComponent comp, TransformComponent xform, Vector2 pos, MapId map, TimeSpan now)
    {
        var suppression = GetSuppression(uid);
        var hold = HoldPosition(comp, pos);
        var inFortifiedNest = comp.NestFire != null && !HasMissingSlots(comp) && (hold - pos).Length() <= 0.8f;

        // Suppression & reload discipline: hit prone inside nest, or step into nearby hard cover if outside!
        if (suppression >= 0.55f || comp.ReloadUntil != TimeSpan.Zero)
        {
            if (suppression >= 0.55f)
                _director.TrySayGuardTactical(uid, TacticalCommsKind.Suppressed, comp.LastKnownThreat, now);

            if (inFortifiedNest)
            {
                EnterProne(uid, comp, now, 1.6f);
            }
            else if (comp.LastKnownThreat is { } threatPos && TryFindGuardCover(uid, pos, threatPos, map, out var cover))
            {
                ExitProne(uid, comp, force: true);
                if ((cover - pos).Length() > 0.45f)
                {
                    Steer(uid, comp, pos, cover, map, now);
                    return;
                }
            }
            else
            {
                EnterProne(uid, comp, now, 1.6f);
            }
        }
        else if (comp.TacticalProne && now >= comp.ProneUntil)
        {
            // Keep prone while shooting at medium/long range from nest for 0.65x accuracy bonus!
            if (!inFortifiedNest || comp.Target == null)
                ExitProne(uid, comp, force: false);
        }

        if ((hold - pos).Length() > ArriveDistance && comp.ReloadUntil == TimeSpan.Zero && suppression < 0.55f)
        {
            ExitProne(uid, comp, force: true);
            if (Steer(uid, comp, pos, hold, map, now))
                comp.StuckCount = 0;
        }

        if (comp.ReloadUntil != TimeSpan.Zero)
            return;

        if (EnsureGun(uid, comp) is not { } gun)
            return;

        // Defensive Frag Grenade: flush South Marines hiding behind cover 5-11.5m in front of the guard's post!
        if (comp.Target == null && comp.FragsLeft > 0 && now >= comp.NextGrenadeAt
            && comp.LastKnownThreat is { } flushPos && (now - comp.LastSeenThreat).TotalSeconds is >= 1.5 and <= 6.5)
        {
            if (TryThrowGuardFrag(uid, comp, pos, flushPos, map, now))
                return;
        }

        // Direct target engagement with velocity leading, fair first-shot warning on players & burst discipline
        if (comp.Target is { } target && Exists(target) && _mobState.IsAlive(target))
        {
            var targetPos = _transform.GetWorldPosition(target);
            var delta = targetPos - pos;
            var dist = delta.Length();

            if (delta.LengthSquared() > 0.0001f)
                _transform.SetWorldRotation(uid, delta.ToWorldAngle());

            if (comp.MoveDir != Vector2.Zero)
                return;

            // Drop prone in nest when engaging beyond 7 tiles for steady Firefight accuracy!
            if (inFortifiedNest && dist > 7.5f)
                EnterProne(uid, comp, now, 2.0f);

            if (comp.AimingAt != target)
            {
                comp.AimingAt = target;
                comp.AimReadyAt = now + TimeSpan.FromSeconds(comp.AimDelay);
                comp.BurstLeft = 0;
                if (comp.ZeroedTarget != target)
                {
                    comp.ZeroedTarget = target;
                    comp.ConsecutiveShotsOnTarget = 0;
                }
            }

            if (now < comp.AimReadyAt || now < comp.BurstPauseUntil || now < comp.NextShot)
                return;

            if (comp.MagAmmo <= 0)
            {
                StartReload(uid, comp, now);
                return;
            }

            if (!HasClearShot(uid, pos, target, map))
                return;

            if (comp.BurstLeft <= 0)
                comp.BurstLeft = Math.Min(comp.MagAmmo, _random.Next(2, 5));

            // Ballistic leading + fair first-shot warning spread on players!
            var projSpeed = gun.Comp.ProjectileSpeedModified > 5f ? gun.Comp.ProjectileSpeedModified : SharedGunSystem.ProjectileSpeed;
            var leadPos = targetPos + comp.TrackedVel * MathF.Min(dist / projSpeed, 0.35f) * 0.72f;
            var errDeg = 2.4f + suppression * 4.5f;
            if (HasComp<ActorComponent>(target))
            {
                if (comp.ConsecutiveShotsOnTarget == 0)
                    errDeg += 3.4f;
                else if (comp.ConsecutiveShotsOnTarget == 1)
                    errDeg += 1.5f;
            }

            var aimDelta = leadPos - pos;
            if (aimDelta.LengthSquared() > 0.25f)
                leadPos = pos + Angle.FromDegrees(_random.NextFloat(-errDeg, errDeg)).RotateVec(aimDelta);

            if (Shoot(uid, gun, xform, leadPos, target))
            {
                comp.MagAmmo = Math.Max(0, comp.MagAmmo - 1);
                comp.BurstLeft--;
                comp.ConsecutiveShotsOnTarget++;
                comp.NextShot = now + TimeSpan.FromSeconds(_random.NextFloat(comp.ShotGapMin, comp.ShotGapMax));

                if (comp.MagAmmo <= 0)
                    StartReload(uid, comp, now);
                else if (comp.BurstLeft <= 0)
                    comp.BurstPauseUntil = now + TimeSpan.FromSeconds(_random.NextFloat(0.65f, 1.25f) + suppression * 0.5f);
            }

            return;
        }

        // Suppressive burst on last known threat position or through freshly popped smoke!
        var supWindow = comp.SmokeBlindTarget && now < comp.SuppressUntil ? 4.5 : 3.2;
        if (comp.LastKnownThreat is { } lastPos && (now - comp.LastSeenThreat).TotalSeconds < supWindow
            && comp.MagAmmo > 6 && now >= comp.NextShot && now >= comp.BurstPauseUntil)
        {
            var delta = lastPos - pos;
            var dist = delta.Length();
            if (dist is > 2.5f and < 17f)
            {
                _transform.SetWorldRotation(uid, delta.ToWorldAngle());
                var firePos = lastPos;
                if (comp.SmokeBlindTarget)
                    firePos = pos + Angle.FromDegrees(_random.NextFloat(-5.5f, 5.5f)).RotateVec(delta);

                if (!Cast(map, pos, delta / dist, dist - 0.5f, uid) && Shoot(uid, gun, xform, firePos, null))
                {
                    comp.MagAmmo = Math.Max(0, comp.MagAmmo - 1);
                    comp.NextShot = now + TimeSpan.FromSeconds(_random.NextFloat(0.28f, 0.50f));
                }
            }
        }
    }

    private bool TryThrowGuardFrag(EntityUid uid, NorthKoreanGuardComponent comp, Vector2 from, Vector2 to, MapId map, TimeSpan now)
    {
        var delta = to - from;
        var dist = delta.Length();
        if (dist < 5.0f || dist > 11.5f)
            return false;

        var dir = delta / dist;
        if (Cast(map, from + dir * 0.45f, dir, MathF.Max(1.0f, dist - 1.2f), uid))
            return false;

        // Strict friendly-fire check: never frag North guards, North soldiers, or civilians!
        var coords = new MapCoordinates(to, map);
        foreach (var (mob, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, 6.0f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (_mobState.IsDead(mob))
                continue;

            if (mob == uid || HasComp<NorthKoreanGuardComponent>(mob))
                return false;

            if (TryComp<MarineComponent>(mob, out var mc) && (mc.Team == "north" || mc.Passive))
                return false;
        }

        var xform = Transform(uid);
        var grenade = Spawn("GrenadeShrapnel", xform.Coordinates.Offset(dir * 0.55f));
        if (!_trigger.ActivateTimerTrigger(grenade, uid))
        {
            QueueDel(grenade);
            return false;
        }

        _transform.SetWorldRotation(uid, dir.ToWorldAngle());
        _throwing.TryThrow(grenade, delta, Math.Clamp(dist * 1.15f, 5.5f, 13.0f), user: uid, compensateFriction: true, recoil: false);
        comp.FragsLeft = Math.Max(0, comp.FragsLeft - 1);
        comp.NextGrenadeAt = now + TimeSpan.FromSeconds(18f);
        _director.TrySayGuardTactical(uid, TacticalCommsKind.ThrowFrag, to, now);
        return true;
    }

    private bool IsRoofedAt(MapId map, Vector2 pos)
    {
        if (!_maps.TryFindGridAt(map, pos, out var gridUid, out var grid) || !TryComp<RoofComponent>(gridUid, out var roof))
            return false;

        var tile = _maps.WorldToTile(gridUid, grid, pos);
        return _roof.IsRooved((gridUid, grid, roof), tile);
    }

    private bool TryFindGuardCover(EntityUid uid, Vector2 pos, Vector2 threatPos, MapId map, out Vector2 bestCover)
    {
        bestCover = pos;
        var bestScore = float.MinValue;
        var found = false;

        for (var i = 0; i < 12; i++)
        {
            var dir = Angle.FromDegrees(i * 30f).ToWorldVec();
            for (var r = 1.6f; r <= 8.5f; r += 1.8f)
            {
                var cand = pos + dir * r;
                if (Cast(map, pos, dir, r, uid))
                    break;

                if (_director.IsPositionHazardous(cand, map, 1.0f))
                    continue;

                var toCand = cand - threatPos;
                var len = toCand.Length();
                if (len < 2.5f)
                    continue;

                if (CastShot(map, threatPos, toCand / len, len, uid, out var hitDist) && len - hitDist is >= 0.3f and <= 2.2f)
                {
                    var score = 15f - r * 1.4f + (IsRoofedAt(map, cand) ? 5.0f : 0f);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestCover = cand;
                        found = true;
                    }

                    break;
                }
            }
        }

        return found;
    }

    private void ActReturn(EntityUid uid, NorthKoreanGuardComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        ExitProne(uid, comp, force: true);
        var post = PostWorld(comp, pos);

        if ((post - pos).Length() > ArriveDistance && !Steer(uid, comp, pos, post, map, now))
            return;

        comp.State = NorthKoreanGuardState.Post;
        comp.Target = null;
        comp.AimingAt = null;
        comp.StuckCount = 0;
        SetCombat(uid, false);
        _transform.SetWorldRotation(uid, comp.PostAngle);
    }

    /// <summary>
    /// Obstacle-avoiding tactical steering with door opening and stuck detection.
    /// Returns true if completely stuck after retries.
    /// </summary>
    private bool Steer(EntityUid uid, NorthKoreanGuardComponent comp, Vector2 pos, Vector2 goal, MapId map, TimeSpan now)
    {
        var delta = goal - pos;
        var len = delta.Length();

        if (len < 0.1f)
            return false;

        var want = delta / len;
        if (now < comp.EscapeUntil)
            want = comp.EscapeDir;

        var reach = MathF.Min(Lookahead, MathF.Max(len, 0.8f));
        if (!CastWithHit(map, pos, want, reach, uid, out var hitDist, out var hitEnt))
        {
            comp.MoveDir = want;
            comp.CommitDir = want;
        }
        else
        {
            if (hitDist < 1.3f && now >= comp.NextOpen && TryComp<DoorComponent>(hitEnt, out var door) && door.State == DoorState.Closed)
            {
                comp.NextOpen = now + TimeSpan.FromSeconds(0.5);
                _door.TryOpen(hitEnt, door, uid, quiet: true);
                comp.MoveDir = Vector2.Zero;
                return false;
            }

            var best = want;
            var bestScore = float.MinValue;
            foreach (var deg in FanAngles)
            {
                var dir = Angle.FromDegrees(deg).RotateVec(want);
                var clear = CastWithHit(map, pos, dir, Lookahead, uid, out var d, out _) ? d : Lookahead;
                var score = clear / Lookahead + MathF.Cos(MathHelper.DegreesToRadians(deg)) * 1.2f;
                if (comp.CommitDir != Vector2.Zero)
                    score += Vector2.Dot(dir, comp.CommitDir) * 0.45f;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = dir;
                }
            }

            comp.MoveDir = best;
            comp.CommitDir = best;
        }

        if (comp.MoveDir != Vector2.Zero)
            _transform.SetWorldRotation(uid, comp.MoveDir.ToWorldAngle());

        if (!comp.WasMoving)
        {
            comp.LastPos = pos;
            comp.NextStuckCheck = now + TimeSpan.FromSeconds(1);
            comp.StuckCount = 0;
            return false;
        }

        if (now < comp.NextStuckCheck)
            return false;

        comp.NextStuckCheck = now + TimeSpan.FromSeconds(1);
        var moved = (pos - comp.LastPos).Length();
        comp.LastPos = pos;

        if (moved >= 0.3f)
        {
            comp.StuckCount = 0;
            return false;
        }

        comp.StuckCount++;
        comp.EscapeDir = Angle.FromDegrees(_random.Prob(0.5f) ? 90f : -90f).RotateVec(comp.MoveDir);
        comp.EscapeUntil = now + TimeSpan.FromSeconds(0.9);
        return comp.StuckCount >= 4;
    }

    private void SetCombat(EntityUid uid, bool value)
    {
        if (TryComp<CombatModeComponent>(uid, out var combat))
            _combat.SetInCombatMode(uid, value, combat);
    }

    private Entity<GunComponent>? EnsureGun(EntityUid uid, NorthKoreanGuardComponent comp)
    {
        if (!_gun.TryGetGun(uid, out var held))
        {
            if (comp.Gun is not { } gunUid || !Exists(gunUid))
            {
                gunUid = Spawn(comp.GunProto, Transform(uid).Coordinates);
                comp.Gun = gunUid;
            }

            _hands.TryForcePickupAnyHand(uid, gunUid, checkActionBlocker: false);

            if (!_gun.TryGetGun(uid, out held))
                return null;
        }

        comp.Gun = held.Owner;
        return held;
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

    private bool HasClearShot(EntityUid self, Vector2 from, EntityUid target, MapId map)
    {
        var to = _transform.GetWorldPosition(target);
        var delta = to - from;
        var dist = delta.Length();

        if (dist < 0.5f)
            return true;

        var dir = delta / dist;
        var side = new Vector2(-dir.Y, dir.X) * 0.35f;

        for (var i = -1; i <= 1; i++)
        {
            var ray = new CollisionRay(from + side * i, dir, ShotMask);

            foreach (var result in _physics.IntersectRay(map, ray, dist, self, false))
            {
                var hit = result.HitEntity;
                if (hit == target || hit == self)
                    continue;

                if (HasComp<NorthKoreanGuardFortificationComponent>(hit))
                    continue;

                if (TryComp<DoorComponent>(hit, out var door) && door.State == DoorState.Open)
                    continue;

                if (result.Distance > dist - 0.35f)
                    continue;

                if (i != 0 && !HasComp<MobStateComponent>(hit))
                    continue;

                // Do not shoot through allied guards or North Korean soldiers!
                if (HasComp<MobStateComponent>(hit) && !_mobState.IsDead(hit))
                {
                    if (HasComp<NorthKoreanGuardComponent>(hit))
                        return false;

                    if (TryComp<MarineComponent>(hit, out var m) && m.Team == "north")
                        return false;
                }

                if (i == 0)
                    return false;
            }
        }

        return true;
    }

    private bool Cast(MapId map, Vector2 from, Vector2 dir, float len, EntityUid self)
    {
        return CastWithHit(map, from, dir, len, self, out _, out _);
    }

    private bool CastWithHit(MapId map, Vector2 from, Vector2 dir, float len, EntityUid self, out float dist, out EntityUid hit)
    {
        dist = len;
        hit = default;
        if (len < 0.05f)
            return false;

        var found = false;
        var ray = new CollisionRay(from, dir, BlockMask);
        foreach (var result in _physics.IntersectRay(map, ray, len, self, false))
        {
            var entity = result.HitEntity;
            if (HasComp<MobStateComponent>(entity))
                continue;

            if (TryComp<DoorComponent>(entity, out var door) && door.State == DoorState.Open)
                continue;

            if (found && result.Distance >= dist)
                continue;

            found = true;
            dist = result.Distance;
            hit = entity;
        }

        return found;
    }

    private bool CastShot(MapId map, Vector2 from, Vector2 dir, float len, EntityUid self, out float dist)
    {
        dist = len;
        if (len < 0.05f)
            return false;

        var found = false;
        var ray = new CollisionRay(from, dir, ShotMask);
        foreach (var result in _physics.IntersectRay(map, ray, len, self, false))
        {
            if (HasComp<MobStateComponent>(result.HitEntity))
                continue;

            if (TryComp<DoorComponent>(result.HitEntity, out var door) && door.State == DoorState.Open)
                continue;

            if (found && result.Distance >= dist)
                continue;

            found = true;
            dist = result.Distance;
        }

        return found;
    }
}

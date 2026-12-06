// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server._Nestation.Firefight;
using Content.Server._Nestation.NorthKoreanGuard;
using Content.Server._Nestation.XenoHive;
using Content.Server.Chat.Systems;
using Content.Server.Light.EntitySystems;
using Content.Server.NPC.Pathfinding;
using Content.Server.Power.EntitySystems;
using Content.Shared._Nestation.Marines;
using Content.Shared._Nestation.Pain;
using Content.Shared._Nestation.XenoHive;
using Content.Shared.Body.Systems;
using Content.Shared.Chat;
using Content.Shared.Climbing.Systems;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Systems;
using Content.Shared.Explosion.Components;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.SSDIndicator;
using Content.Shared.Standing;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Throwing;
using Content.Shared.Trigger.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineSystem : EntitySystem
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
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedDoorSystem _door = default!;
    [Dependency] private SharedEntityStorageSystem _storage = default!;
    [Dependency] private SharedStorageSystem _itemStorage = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private BloodstreamSystem _bloodstream = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MarineMissionSystem _mission = default!;
    [Dependency] private MarineEmplacementSystem _emplacement = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedRoofSystem _roof = default!;
    [Dependency] private MarineReactionSystem _reaction = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private MarineCivilianLifeSystem _life = default!;
    [Dependency] private MarineTacticalDirectorSystem _director = default!;
    [Dependency] private PathfindingSystem _pathfinding = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private TriggerSystem _trigger = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private ClimbSystem _climb = default!;
    [Dependency] private HandheldLightSystem _handheldLight = default!;
    [Dependency] private ExpendableLightSystem _expendable = default!;
    [Dependency] private PowerReceiverSystem _powerReceiver = default!;

    private const int BlockMask = (int) CollisionGroup.MobMask;
    private const int ShotMask = (int) CollisionGroup.BulletImpassable;

    private const float ThinkInterval = 0.13f;
    private const float ScanInterval = 0.28f;
    private const float Lookahead = 3.2f;
    private const float SideOffset = 0.28f;
    private const float DoorTargetRange = 5.5f;

    // Reusable scratch collections (avoid per-tick heap allocations)
    private readonly List<(EntityUid Ent, float Score, Vector2 Pos)> _targetCandidates = new(16);
    private readonly HashSet<EntityUid> _seenStructures = new(16);
    private readonly List<EntityUid> _expiredIgnored = new(8);
    private readonly List<(Vector2 Pos, MapId Map)> _alivePlayerPositions = new(16);
    private TimeSpan _nextCorpseCleanup;

    // Track per-team medic counter so roughly 1 in 5 soldiers becomes a field Combat Medic
    private int _southSpawnCounter;
    private int _northSpawnCounter;

    private static readonly float[] FanAngles = { 0f, 35f, -35f, 75f, -75f, 125f, -125f };

    public override void Initialize()
    {
        base.Initialize();

        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _nextCorpseCleanup = TimeSpan.Zero;
            _southSpawnCounter = 0;
            _northSpawnCounter = 0;
        });
        SubscribeLocalEvent<MarineComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<MarineComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<MarineComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<MarineComponent, MobStateChangedEvent>(OnMobState);
        SubscribeLocalEvent<GunComponent, AmmoShotEvent>(OnAnyShot);
        SubscribeLocalEvent<ExplosiveComponent, EntityTerminatingEvent>(OnExplosiveGone);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawned);
    }

    private void OnPlayerSpawned(PlayerSpawnCompleteEvent ev)
    {
        // Auto-turn on every player's pocket tactical flashlight on spawn!
        var mob = ev.Mob;
        if (!Exists(mob))
            return;

        foreach (var slot in new[] { "pocket1", "pocket2" })
        {
            if (_inventory.TryGetSlotEntity(mob, slot, out var item)
                && TryComp<HandheldLightComponent>(item, out var lightComp)
                && !lightComp.Activated)
            {
                _handheldLight.TurnOn(mob, (item.Value, lightComp));
            }
        }
    }

    private void OnShutdown(Entity<MarineComponent> ent, ref ComponentShutdown args)
    {
        CancelPath(ent.Comp);
        _director.ReleaseCover(ent.Owner);
    }

    private void OnMapInit(Entity<MarineComponent> ent, ref MapInitEvent args)
    {
        RemComp<SSDIndicatorComponent>(ent);
        RemComp<SatiationComponent>(ent);
        RemComp<SatiationDamageComponent>(ent);
        RemComp<SatiationSpeedModifierComponent>(ent);
        RemComp<SatiationCounterAlertComponent>(ent);

        _thresholds.SetMobStateThreshold(ent, FixedPoint2.New(ent.Comp.CriticalHealth), MobState.Critical);
        _thresholds.SetMobStateThreshold(ent, FixedPoint2.New(ent.Comp.DeadHealth), MobState.Dead);

        PickGun(ent.Comp);

        var now = _timing.CurTime;
        var pos = _transform.GetWorldPosition(ent);
        ent.Comp.NextThink = now + TimeSpan.FromSeconds(_random.NextFloat(0f, ThinkInterval));
        ent.Comp.NextCover = now + TimeSpan.FromSeconds(_random.NextFloat(1.5f, 4.5f));
        ent.Comp.NextSectorScan = now + TimeSpan.FromSeconds(_random.NextFloat(1.5f, 4.0f));
        ent.Comp.LastPos = pos;
        ent.Comp.OscAnchor = pos;
        ent.Comp.OscLast = pos;
        ent.Comp.OscSince = now;
        if (ent.Comp.Static)
            ent.Comp.OriginalMgPos = pos;

        if (ent.Comp.Passive)
        {
            ent.Comp.Running = false;
            ent.Comp.Boldness = _random.NextFloat();
            ent.Comp.Hunger = _random.NextFloat(0.1f, 0.6f);
            ent.Comp.Thirst = _random.NextFloat(0.1f, 0.5f);
            if (ent.Comp.BaseStaff)
                EquipAndTurnOnFlashlight(ent);
            return;
        }

        // v4.0: Zero static barricade/emplacement binding for combat units — every soldier is free & mobile!
        ent.Comp.Static = false;
        ent.Comp.CanBuild = false;
        ent.Comp.CanRemanEmplacement = false;

        AssignTacticalRoleAndKit(ent, ent.Comp);
        EquipAndTurnOnFlashlight(ent);
        EquipCrowbar(ent);

        if (TryComp<CombatModeComponent>(ent, out var combat))
            _combat.SetInCombatMode(ent, true, combat);

        EnsureGun(ent, ent.Comp);
    }

    private void EquipCrowbar(EntityUid uid)
    {
        if (!Exists(uid))
            return;

        // Every combat soldier carries a real Crowbar (stored in pocket2 / belt / backpack) to pry unpowered airlocks!
        var crowbar = Spawn("Crowbar", Transform(uid).Coordinates);
        if (_inventory.TryEquip(uid, crowbar, "pocket2", silent: true, force: true))
            return;

        foreach (var slot in new[] { "belt", "back" })
        {
            if (_inventory.TryGetSlotEntity(uid, slot, out var container)
                && _itemStorage.Insert(container.Value, crowbar, out _, playSound: false))
            {
                return;
            }
        }

        QueueDel(crowbar);
    }

    private void EquipAndTurnOnFlashlight(EntityUid uid)
    {
        if (!Exists(uid))
            return;

        // If soldier already has a flashlight in pocket, just switch it ON!
        foreach (var slot in new[] { "pocket1", "pocket2" })
        {
            if (_inventory.TryGetSlotEntity(uid, slot, out var existing)
                && TryComp<HandheldLightComponent>(existing, out var existingLight))
            {
                _handheldLight.TurnOn(uid, (existing.Value, existingLight));
                return;
            }
        }

        var light = Spawn("FlashlightLantern", Transform(uid).Coordinates);
        var equipped = _inventory.TryEquip(uid, light, "pocket1", silent: true, force: true)
                       || _inventory.TryEquip(uid, light, "pocket2", silent: true, force: true);
        if (!equipped)
        {
            QueueDel(light);
            return;
        }

        if (TryComp<HandheldLightComponent>(light, out var lightComp))
            _handheldLight.TurnOn(uid, (light, lightComp));
    }

    private void AssignTacticalRoleAndKit(EntityUid uid, MarineComponent comp)
    {
        var protoId = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
        var gunId = comp.GunProto.Id;

        if (comp.Role != MarineRole.Auto)
        {
            comp.TacticalRole = comp.Role;
        }
        else if (comp.Static || gunId.Contains("Hmg", StringComparison.OrdinalIgnoreCase))
        {
            comp.TacticalRole = MarineRole.Gunner;
        }
        else if (comp.Lecturer || protoId.Contains("Officer", StringComparison.OrdinalIgnoreCase))
        {
            comp.TacticalRole = MarineRole.Officer;
            comp.CanLeadSquad = true;
        }
        else if (protoId.Contains("Elite", StringComparison.OrdinalIgnoreCase))
        {
            comp.TacticalRole = MarineRole.Elite;
            comp.CanLeadSquad = true;
        }
        else if (comp.Police)
        {
            comp.TacticalRole = MarineRole.Police;
        }
        else if (gunId.Contains("Shotgun", StringComparison.OrdinalIgnoreCase))
        {
            comp.TacticalRole = MarineRole.Breacher;
        }
        else if (gunId.Contains("Estoc", StringComparison.OrdinalIgnoreCase) || gunId.Contains("Sniper", StringComparison.OrdinalIgnoreCase))
        {
            comp.TacticalRole = MarineRole.Marksman;
        }
        else if (gunId.Contains("Smg", StringComparison.OrdinalIgnoreCase) || gunId.Contains("Drozd", StringComparison.OrdinalIgnoreCase))
        {
            comp.TacticalRole = MarineRole.Assault;
        }
        else
        {
            // Periodically designate riflemen as Combat Medic (1 in 5) or Combat Engineer (1 in 6)!
            if (comp.Team == "south")
            {
                _southSpawnCounter++;
                if (_southSpawnCounter % 5 == 0)
                {
                    comp.TacticalRole = MarineRole.Medic;
                    EquipMedicHelmet(uid);
                }
                else if (_southSpawnCounter % 6 == 2)
                {
                    comp.TacticalRole = MarineRole.Engineer;
                    EquipEngineerGear(uid);
                }
                else
                {
                    comp.TacticalRole = MarineRole.Rifleman;
                }
            }
            else
            {
                _northSpawnCounter++;
                if (_northSpawnCounter % 5 == 0)
                    comp.TacticalRole = MarineRole.Medic;
                else if (_northSpawnCounter % 6 == 2)
                    comp.TacticalRole = MarineRole.Engineer;
                else
                    comp.TacticalRole = MarineRole.Rifleman;
            }
        }

        // Compute effective skill by role + small per-soldier personality variance (balanced parity!)
        var baseSkill = comp.TacticalRole switch
        {
            MarineRole.Elite => 0.90f,
            MarineRole.Officer => 0.85f,
            MarineRole.Marksman => 0.84f,
            MarineRole.Gunner => 0.78f,
            MarineRole.Assault => 0.74f,
            MarineRole.Breacher => 0.75f,
            MarineRole.Engineer => 0.75f,
            MarineRole.Medic => 0.72f,
            MarineRole.Police => 0.72f,
            _ => comp.Team == "south" ? 0.73f : 0.75f,
        };

        comp.EffectiveSkill = Math.Clamp(MathF.Max(comp.Skill, baseSkill) + _random.NextFloat(-0.06f, 0.06f), 0.45f, 0.98f);
        comp.Boldness = comp.TacticalRole switch
        {
            MarineRole.Breacher or MarineRole.Elite => _random.NextFloat(0.75f, 0.95f),
            MarineRole.Assault => _random.NextFloat(0.65f, 0.85f),
            MarineRole.Marksman or MarineRole.Medic => _random.NextFloat(0.35f, 0.55f),
            _ => _random.NextFloat(0.45f, 0.75f),
        };

        // Flanker propensity
        if (!comp.Static)
        {
            comp.Flanker = comp.TacticalRole switch
            {
                MarineRole.Assault or MarineRole.Breacher => true,
                MarineRole.Elite => _random.Prob(0.65f),
                MarineRole.Rifleman => _random.Prob(0.35f),
                _ => false,
            };
        }

        // Weapon doctrine magazine & reload defaults
        var doctrine = GetDoctrine(comp);
        comp.EffectiveMagSize = comp.MagSize > 0 ? comp.MagSize : doctrine.MagSize;
        comp.MagAmmo = comp.EffectiveMagSize;
        comp.EffectiveReloadTime = comp.ReloadTime > 0f ? comp.ReloadTime : doctrine.ReloadSeconds;

        // Tactical ordnance, C4 breaching & medical loadout defaults (rich real-war combat!)
        comp.FragsLeft = comp.FragGrenades >= 0
            ? comp.FragGrenades
            : comp.TacticalRole switch
            {
                MarineRole.Elite => 2,
                MarineRole.Rifleman => _random.Prob(0.70f) ? 1 : 0,
                MarineRole.Assault => _random.Prob(0.65f) ? 1 : 0,
                MarineRole.Officer => 2,
                _ => 0,
            };

        comp.FlashesLeft = comp.FlashGrenades >= 0
            ? comp.FlashGrenades
            : comp.TacticalRole switch
            {
                MarineRole.Breacher => 2,
                MarineRole.Elite => 2,
                MarineRole.Assault => _random.Prob(0.55f) ? 1 : 0,
                _ => 0,
            };

        // v4.0: AI bots never throw smoke grenades!
        comp.SmokesLeft = 0;

        comp.BreachChargesLeft = comp.BreachCharges >= 0
            ? comp.BreachCharges
            : comp.TacticalRole switch
            {
                MarineRole.Engineer => 4,
                MarineRole.Breacher => 3,
                MarineRole.Elite or MarineRole.Officer or MarineRole.Assault => 2,
                MarineRole.Rifleman => 1,
                _ => 0,
            };

        comp.MedsLeft = comp.MedCharges >= 0
            ? comp.MedCharges
            : comp.TacticalRole switch
            {
                MarineRole.Medic => 4, // Finite combat medical kit!
                MarineRole.Elite or MarineRole.Officer => 2,
                MarineRole.Gunner => 1,
                _ => 1,
            };
    }

    private void EquipMedicHelmet(EntityUid uid)
    {
        if (!Exists(uid))
            return;

        if (_inventory.TryGetSlotEntity(uid, "head", out var oldHat))
        {
            if (TryComp<MarineComponent>(uid, out var comp))
                comp.IgnoreRemovalUntil = _timing.CurTime + TimeSpan.FromSeconds(1);

            _inventory.TryUnequip(uid, "head", silent: true, force: true);
            QueueDel(oldHat);
        }

        var helmet = Spawn("ClothingHeadHelmetKoreanMedic", Transform(uid).Coordinates);
        if (!_inventory.TryEquip(uid, helmet, "head", silent: true, force: true))
            QueueDel(helmet);
    }

    private void EquipEngineerGear(EntityUid uid)
    {
        if (!Exists(uid))
            return;

        if (_inventory.TryGetSlotEntity(uid, "head", out var oldHat))
        {
            if (TryComp<MarineComponent>(uid, out var comp))
                comp.IgnoreRemovalUntil = _timing.CurTime + TimeSpan.FromSeconds(1);

            _inventory.TryUnequip(uid, "head", silent: true, force: true);
            QueueDel(oldHat);
        }

        var hardhat = Spawn("ClothingHeadHatHardhatYellow", Transform(uid).Coordinates);
        if (!_inventory.TryEquip(uid, hardhat, "head", silent: true, force: true))
            QueueDel(hardhat);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        if (now >= _nextPassageRefresh)
        {
            _nextPassageRefresh = now + TimeSpan.FromSeconds(8);
            RefreshPassages(now);
        }

        if (now >= _nextCorpseCleanup)
        {
            _nextCorpseCleanup = now + TimeSpan.FromSeconds(12);
            CleanupOldNpcCorpses(now);
        }

        // Snapshot alive player coordinates once per tick for distance-LOD AI budgeting!
        _alivePlayerPositions.Clear();
        var pQuery = EntityQueryEnumerator<ActorComponent, MobStateComponent, TransformComponent>();
        while (pQuery.MoveNext(out _, out _, out var pState, out var pXform))
        {
            if (pState.CurrentState == MobState.Alive && pXform.MapID != MapId.Nullspace)
                _alivePlayerPositions.Add((_transform.GetWorldPosition(pXform), pXform.MapID));
        }

        var query = EntityQueryEnumerator<MarineComponent, TransformComponent, InputMoverComponent>();

        while (query.MoveNext(out var uid, out var comp, out var xform, out var mover))
        {
            if (HasComp<ActorComponent>(uid))
                continue;

            if (!_mobState.IsAlive(uid))
            {
                comp.MoveDir = Vector2.Zero;
                ApplyMovement(uid, comp, mover);

                // Gritty war atmosphere: critically wounded (300-th) soldiers cry out for a medic instead of lying silent!
                if (!comp.Passive && _mobState.IsCritical(uid) && now >= comp.NextWoundedCry)
                {
                    comp.NextWoundedCry = now + TimeSpan.FromSeconds(_random.NextFloat(14f, 24f));
                    _director.TrySayTactical(uid, comp, TacticalCommsKind.WoundedCry, null, now);
                }

                continue;
            }

            if (TryComp<MarineParachuteComponent>(uid, out var chute))
            {
                if (now < chute.Start + TimeSpan.FromSeconds(chute.Duration))
                {
                    comp.MoveDir = Vector2.Zero;
                    ApplyMovement(uid, comp, mover);
                    continue;
                }

                RemComp<MarineParachuteComponent>(uid);
            }

            if (now >= comp.NextThink)
            {
                // Distance-LOD think intervals: ultra-snappy (~8 Hz) in combat or near players, relaxed far in the rear!
                float interval;
                if (comp.BaseStaff)
                {
                    interval = 0.36f;
                }
                else if (comp.Passive)
                {
                    interval = 0.42f;
                }
                else if (comp.Target != null)
                {
                    interval = ThinkInterval;
                }
                else
                {
                    var nearPlayer = IsNearAnyPlayer(_transform.GetWorldPosition(xform), xform.MapID, 32f);
                    interval = nearPlayer
                        ? ThinkInterval
                        : (comp.Alertness > 0.2f ? 0.22f : 0.34f);
                }

                comp.NextThink = now + TimeSpan.FromSeconds(interval);
                Think(uid, comp, xform, now);
            }

            ApplyMovement(uid, comp, mover);
        }
    }

    private bool IsNearAnyPlayer(Vector2 pos, MapId map, float radius)
    {
        var rSq = radius * radius;
        for (var i = 0; i < _alivePlayerPositions.Count; i++)
        {
            var p = _alivePlayerPositions[i];
            if (p.Map == map && (p.Pos - pos).LengthSquared() <= rSq)
                return true;
        }

        return false;
    }

    private void CleanupOldNpcCorpses(TimeSpan now)
    {
        // Keep up to 22 recent AI corpses on the battlefield for immersion/looting; despawn ancient 75s+ AI bodies to keep TPS locked!
        var corpses = new List<(EntityUid Uid, TimeSpan DiedAt)>();
        var q = EntityQueryEnumerator<MarineComponent, MobStateComponent>();
        while (q.MoveNext(out var uid, out var comp, out var state))
        {
            if (state.CurrentState != MobState.Dead || HasComp<ActorComponent>(uid) || comp.BaseStaff)
                continue;

            if (comp.DiedAt == TimeSpan.Zero)
                comp.DiedAt = now;

            if (TryComp<PullableComponent>(uid, out var pullable) && pullable.BeingPulled)
                continue;

            corpses.Add((uid, comp.DiedAt));
        }

        if (corpses.Count <= 22)
            return;

        corpses.Sort((a, b) => a.DiedAt.CompareTo(b.DiedAt));
        var excess = corpses.Count - 22;
        for (var i = 0; i < excess; i++)
        {
            if ((now - corpses[i].DiedAt).TotalSeconds >= 75.0)
                QueueDel(corpses[i].Uid);
        }
    }

    private void ApplyMovement(EntityUid uid, MarineComponent comp, InputMoverComponent mover)
    {
        var input = comp.MoveDir;
        if (input != Vector2.Zero)
            input = (-_mover.GetParentGridAngle(mover)).RotateVec(input);

        // If soldier is deliberately holding steady to shoot, prone in cover, or dragging a wounded buddy, don't sprint
        var sprint = comp.Running && !comp.TacticalProne && !comp.AimHoldStill && !comp.DraggingPatient;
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

    private void PickGun(MarineComponent comp)
    {
        if (comp.GunPool.Count == 0)
            return;

        var total = 0f;
        foreach (var weight in comp.GunPool.Values)
            total += weight;

        var roll = _random.NextFloat(0f, total);
        foreach (var (proto, weight) in comp.GunPool)
        {
            roll -= weight;
            if (roll > 0f)
                continue;

            comp.GunProto = proto;
            return;
        }
    }

    private void OnMobState(EntityUid uid, MarineComponent comp, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Alive)
            return;

        CancelPath(comp);
        StopBuddyDrag(uid, comp);
        _director.ReleaseCover(uid);

        if (args.NewMobState == MobState.Dead)
        {
            comp.DiedAt = _timing.CurTime;

            if (comp.DeleteGunOnDeath && comp.Gun is { } gun && Exists(gun))
            {
                comp.IgnoreRemovalUntil = _timing.CurTime + TimeSpan.FromSeconds(2);
                QueueDel(gun);
                comp.Gun = null;
            }

            if (comp.Emplacement is { } emplacement)
                _emplacement.GunnerDied(emplacement);

            if (!comp.Passive)
                _director.OnSquadMemberDied(uid, comp, _timing.CurTime);
        }
        else if (args.NewMobState == MobState.Critical && !comp.Passive)
        {
            // Notify nearby allies that a soldier is down in critical condition (for Combat Medic!)
            comp.Morale = MathF.Max(0.15f, comp.Morale - 0.35f);
            if (comp.Emplacement is { } emplacement)
                _emplacement.GunnerDied(emplacement);
        }
    }

    private void OnDamageChanged(EntityUid uid, MarineComponent comp, DamageChangedEvent args)
    {
        Entity<MarineComponent> ent = (uid, comp);
        var now = _timing.CurTime;

        if (args.Origin is { } origin && args.DamageIncreased)
        {
            _reaction.OnAggression(origin, uid, now);

            // Immediate combat awareness of attacker's direction & intel reporting
            if (!comp.Passive && Exists(origin) && origin != uid && !HasComp<ActorComponent>(uid))
            {
                var originXform = Transform(origin);
                if (originXform.MapID == Transform(uid).MapID)
                {
                    var originPos = _transform.GetWorldPosition(originXform);
                    comp.ThreatOrigin = originPos;
                    comp.ThreatOriginTime = now;
                    comp.Alertness = 1f;
                    comp.Morale = MathF.Max(0.15f, comp.Morale - 0.08f);

                    if (IsEnemy(comp, origin))
                    {
                        var vel = TryComp<Robust.Shared.Physics.Components.PhysicsComponent>(origin, out var body)
                            ? body.LinearVelocity
                            : Vector2.Zero;
                        _director.ReportContact(comp.Team, uid, origin, originPos, vel, originXform.MapID, 18f, now);

                        if (comp.Target == null && HasClearShot(uid, comp, _transform.GetWorldPosition(uid), origin, originXform.MapID))
                        {
                            comp.Target = origin;
                            comp.EngageSince = now;
                            comp.AimReadyAt = now + TimeSpan.FromSeconds(0.22f);
                        }
                    }
                }
            }
        }

        if (_mobState.IsDead(ent))
            return;

        if (args.DamageIncreased)
            ent.Comp.LastDamaged = now;

        if (!TryComp<DamageableComponent>(ent, out var damageable)
            || !_thresholds.TryGetThresholdForState(ent, MobState.Critical, out var critical)
            || critical.Value <= FixedPoint2.Zero)
        {
            return;
        }

        var fraction = _damageable.GetPositiveDamage((ent, damageable)).GetTotal().Float() / critical.Value.Float();
        var step = Math.Clamp((int) MathF.Floor(fraction * 10f), 0, 10);

        if (step < ent.Comp.LastScreamStep)
        {
            ent.Comp.LastScreamStep = step;
            return;
        }

        if (step == ent.Comp.LastScreamStep)
            return;

        ent.Comp.LastScreamStep = step;

        if (now < ent.Comp.NextScream)
            return;

        ent.Comp.NextScream = now + TimeSpan.FromSeconds(ent.Comp.ScreamCooldown);
        _chat.TryEmoteWithChat(ent, "Scream", forceEmote: true);
    }

    private void OnAnyShot(Entity<GunComponent> ent, ref AmmoShotEvent args)
    {
        var xform = Transform(ent);
        if (xform.MapID == MapId.Nullspace)
            return;

        var holder = xform.ParentUid;
        var pos = _transform.GetWorldPosition(xform);
        var team = "player";

        if (TryComp<MarineComponent>(holder, out var marine))
            team = marine.Team;
        else if (HasComp<NorthKoreanGuardComponent>(holder))
            team = "north";
        else if (HasComp<ActorComponent>(holder))
            team = _reaction.IsSouthPlayer(holder) ? "south" : "player";

        // Larger weapons (LMG / Shotgun / Sniper) carry further acoustically
        var protoId = MetaData(ent).EntityPrototype?.ID ?? string.Empty;
        var loudness = protoId.Contains("Hmg", StringComparison.OrdinalIgnoreCase) || protoId.Contains("Sniper", StringComparison.OrdinalIgnoreCase)
            ? 34f
            : protoId.Contains("Shotgun", StringComparison.OrdinalIgnoreCase)
                ? 28f
                : 24f;

        _director.RecordAcoustic(pos, xform.MapID, team, loudness, isExplosion: false, _timing.CurTime);
    }

    private Entity<GunComponent>? EnsureGun(EntityUid uid, MarineComponent comp)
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

    public bool ForceShoot(EntityUid uid, EntityUid target)
    {
        if (!TryComp<MarineComponent>(uid, out var comp) || EnsureGun(uid, comp) is not { } gun)
            return false;

        var xform = Transform(uid);
        var from = _transform.GetWorldPosition(xform);
        var to = _transform.GetWorldPosition(target);

        if ((to - from).LengthSquared() > 0.01f)
            _transform.SetWorldRotation(uid, (to - from).ToWorldAngle());

        return Shoot(uid, gun, xform, to, target);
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

    private float GetFlinch(EntityUid uid)
    {
        return TryComp<FirefightComponent>(uid, out var ff) ? ff.Flinch : 0f;
    }

    private float GetStillTime(EntityUid uid)
    {
        return TryComp<FirefightComponent>(uid, out var ff) ? ff.StillTime : 0f;
    }

    private float GetPainIntensity(EntityUid uid)
    {
        return TryComp<PainComponent>(uid, out var pain) ? pain.Intensity : 0f;
    }

    private void EnterProne(EntityUid uid, MarineComponent comp, TimeSpan now, float minSeconds = 1.6f)
    {
        if (comp.Static || comp.TacticalProne || now < comp.NextProneChange)
            return;

        if (_standing.Down(uid, playSound: false, dropHeldItems: false))
        {
            comp.TacticalProne = true;
            comp.ProneUntil = now + TimeSpan.FromSeconds(minSeconds);
            comp.NextProneChange = now + TimeSpan.FromSeconds(1.2f);
        }
    }

    private void ExitProne(EntityUid uid, MarineComponent comp, TimeSpan now, bool force = false)
    {
        if (!comp.TacticalProne && !_standing.IsDown(uid))
            return;

        if (!force && now < comp.ProneUntil)
            return;

        _standing.Stand(uid);
        comp.TacticalProne = false;
        comp.NextProneChange = now + TimeSpan.FromSeconds(1.0f);
    }

    private void Think(EntityUid uid, MarineComponent comp, TransformComponent xform, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(xform);
        var map = xform.MapID;

        if (TryComp<PullableComponent>(uid, out var pullable) && pullable.BeingPulled)
        {
            // Don't resist if an allied medic is pulling us to safety!
            var pulledByAlly = pullable.Puller is { } puller
                               && TryComp<MarineComponent>(puller, out var pullerMarine)
                               && pullerMarine.Team == comp.Team;

            comp.MoveDir = Vector2.Zero;
            if (!pulledByAlly && now >= comp.NextResist)
            {
                comp.NextResist = now + TimeSpan.FromSeconds(0.6);
                _pulling.TryStopPull(uid, pullable, uid);
            }

            return;
        }

        if (comp.BaseStaff)
        {
            ThinkBaseStaff(uid, comp, pos, map, now);
            return;
        }

        if (comp.Passive)
        {
            ThinkCivilian(uid, comp, pos, map, now);
            return;
        }

        if (EnsureGun(uid, comp) is not { } gun)
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        if (comp.Scene != null)
        {
            ExitProne(uid, comp, now, force: true);
            ThinkScripted(uid, comp, pos, map, now);
            return;
        }

        // Record original MG emplacement world position lazily (MarineEmplacementSystem sets Emplacement after MapInit)
        if (comp.Emplacement is { } empForPos && comp.OriginalMgPos == null && Exists(empForPos))
            comp.OriginalMgPos = _transform.GetWorldPosition(empForPos);

        // Expire stale direct player orders
        if (comp.DirectPlayerOrder != PlayerCommandKind.None
            && (now >= comp.DirectOrderUntil
                || (comp.PlayerOrderIssuer is { } issuer && (!Exists(issuer) || !_mobState.IsAlive(issuer)))))
        {
            comp.DirectPlayerOrder = PlayerCommandKind.None;
            comp.PlayerOrderIssuer = null;
            comp.DirectOrderUntil = TimeSpan.Zero;
        }

        // Recover alertness & morale gradually out of combat
        comp.Alertness = MathF.Max(0f, comp.Alertness - 0.008f);
        comp.Morale = MathF.Min(1f, comp.Morale + 0.004f);

        // Harvest any completed async A* path
        HarvestPathResult(uid, comp, pos);

        // Validate current target
        if (comp.Target is { } current && (!Exists(current) || !IsValidTarget(current)))
        {
            comp.Target = null;
            comp.TrackedTarget = null;
            comp.ZeroedTarget = null;
            comp.ConsecutiveShotsOnTarget = 0;
        }

        // Perception scan (visual + smoke occlusion + acoustic + shared team intel)
        if (now >= comp.NextScan)
        {
            comp.NextScan = now + TimeSpan.FromSeconds(ScanInterval);
            AcquireTarget(uid, comp, pos, map, now);
        }

        // 1. TOP PRIORITY: Immediate lethal hazard evasion (grenades, mortars, airstrike rockets, flares, ACV-30, reactor!)
        if (!IsBunkerGunner(comp) && CheckAndEvadeHazards(uid, comp, pos, map, now))
            return;

        // 1b. Active Crowbar Door Prying (unpowered airlocks!)
        if (UpdateDoorPrying(uid, comp, pos, map, now))
            return;

        // 2. Combat Engineer Field Strongpoint construction (3-tile sandbag firing line + light + field ammo/bandages!)
        var suppression = GetSuppression(uid);
        if (UpdateEngineerFortification(uid, comp, pos, map, suppression, now))
            return;

        // Legacy fortification finish (no-op unless manually triggered)
        if (comp.BuildAt is { } buildAt)
        {
            var threatClose = comp.Target is { } bt && Exists(bt) && (_transform.GetWorldPosition(bt) - pos).Length() < 4.5f;
            if (threatClose || (now - comp.LastDamaged).TotalSeconds < 0.8)
            {
                comp.BuildAt = null;
            }
            else
            {
                comp.MoveDir = Vector2.Zero;
                if (now >= buildAt)
                    FinishBuild(uid, comp, xform, pos, now);
                return;
            }
        }

        var dmgFrac = DamageFraction(uid);
        var squad = _director.GetSquad(comp.SquadId);

        // 3. Reload state update
        UpdateReloadState(uid, comp, now);

        // 4. Self-aid (field dressing behind cover)
        if (UpdateSelfAid(uid, comp, pos, map, dmgFrac, suppression, now))
            return;

        // 5. Combat Medic / Buddy Drag & Rescue (prioritize dragging & stabilizing critical allies/players!)
        if (!comp.Static && UpdateMedicRescue(uid, comp, pos, map, suppression, now))
            return;

        // Ensure no stale drag left active outside rescue mode
        if (comp.DraggingPatient)
            StopBuddyDrag(uid, comp);

        // Gather target spatial data
        var targetPos = Vector2.Zero;
        var targetDist = float.MaxValue;
        var hasTarget = false;

        if (comp.Target is { } target)
        {
            targetPos = _transform.GetWorldPosition(target);
            targetDist = (targetPos - pos).Length();
            hasTarget = true;

            var doctrine = GetDoctrine(comp);
            var maxTrackRange = doctrine.MaxRange + 1.2f;
            var smokeBlocked = IsOccludedBySmoke(pos, targetPos, map);
            if (targetDist > maxTrackRange || smokeBlocked)
            {
                // Lost sight — switch to memory & suppressive pre-aim / blind-fire through smoke!
                comp.SuppressPos = targetPos;
                var supSecs = smokeBlocked
                    ? (doctrine.PrefersSuppress ? 5.0f : 2.8f)
                    : (doctrine.PrefersSuppress ? 4.0f : 2.2f);
                comp.SuppressUntil = now + TimeSpan.FromSeconds(supSecs);
                comp.Target = null;
                hasTarget = false;
            }
            else
            {
                comp.LastKnown = targetPos;
                comp.LastSeen = now;
                comp.Alertness = 1f;
                UpdateTargetTracking(comp, target, targetPos, now);

                if (HasComp<MobStateComponent>(target))
                {
                    UpdateMemory(comp, target, targetPos, now);
                    _director.ReportContact(comp.Team, uid, target, targetPos, comp.TrackedVel, map, ComputeContactThreat(uid, comp, target, targetDist), now);
                }
            }
        }

        // 6. Execute tactical movement, cover/peek, bounding overwatch, flanking, emplacement re-manning, or objectives
        var goal = DecideTacticalGoal(uid, comp, squad, pos, map, hasTarget, targetPos, targetDist, suppression, dmgFrac, now);

        // 7. Decide posture (prone vs standing) and weapon fire / ordnance / suppression
        ExecuteCombatActions(uid, comp, squad, gun, xform, pos, map, hasTarget, targetPos, targetDist, suppression, now);

        // 8. Navigate cleanly to tactical goal (Hybrid A* + smooth local steering + friendly-fire sidestep)
        ApplyTacticalNavigation(uid, comp, pos, goal, hasTarget, targetPos, map, now);

        // 9. Facing discipline: look at target / suppress point / threat / sector sweep
        UpdateFacing(uid, comp, pos, hasTarget, targetPos, now);

        // 10. Anti-stuck & oscillation recovery
        CheckStuckAndOscillation(uid, comp, pos, map, now);
    }

    private bool IsBunkerGunner(MarineComponent comp)
    {
        return comp.Emplacement is { } emp
               && TryComp<MarineEmplacementComponent>(emp, out var empComp)
               && empComp.Bunker;
    }

    private void StopBuddyDrag(EntityUid uid, MarineComponent comp)
    {
        comp.DraggingPatient = false;
        comp.DragSafeDest = null;

        if (TryComp<PullerComponent>(uid, out var puller)
            && puller.Pulling is { } pulled
            && TryComp<PullableComponent>(pulled, out var pullable))
        {
            _pulling.TryStopPull(pulled, pullable, uid);
        }
    }
}

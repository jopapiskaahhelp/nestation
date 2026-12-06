// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Shared._Nestation.Marines;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Server.Chat.Managers;
using Content.Server.GameTicking;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineMissionSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedDoorSystem _door = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MarineSupplySystem _supply = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private MarineReactionSystem _reaction = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private MarineTacticalDirectorSystem _director = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private GameTicker _gameTicker = default!;

    private const int MaxAliveNorthCombatants = 40;
    private const int MaxAliveSouthCombatants = 32;
    // Grid-local coordinate of DPRK Southern HQ Base & 3 wall-verified lane exits (immune to random map offset/rotation!)
    private static readonly Vector2 DprkBaseLocalPos = new(-81.5f, -91.5f);
    private static readonly Vector2[] DprkLaneSpawnLocals =
    {
        new(-110f, -52f),  // West corridor exit (БУРЯ / ПРИЗРАК)
        new(-81.5f, -74f), // Center fortress gate (ГРАНИТ / БАСТИОН / МОЛОТ)
        new(-64f, -52f),   // East avenue exit (ВИХРЬ / ПРИЗРАК)
    };

    private readonly List<PendingQrfWave> _qrfWaves = new();
    private TimeSpan _autoStartAt;
    private bool _announced60s;
    private bool _announced15s;
    private bool _announcedReactorThreat;
    private bool _baseAndFortressInitialized;
    private EntityUid? _hajinGridUid;
    private TimeSpan _nextSouthWaveAt;
    private TimeSpan _nextNorthWaveAt;

    private sealed class PendingQrfWave
    {
        public string MissionId = "dday";
        public MapId Map;
        public Vector2 SpawnOrigin;
        public Vector2 TargetFlagPos;
        public int FlagOrder;
        public int Count;
        public TimeSpan SpawnAt;
    }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _qrfWaves.Clear();
            _autoStartAt = TimeSpan.Zero;
            _announced60s = false;
            _announced15s = false;
            _announcedReactorThreat = false;
            _baseAndFortressInitialized = false;
            _hajinGridUid = null;
            _nextSouthWaveAt = TimeSpan.Zero;
            _nextNorthWaveAt = TimeSpan.Zero;
        });
        SubscribeLocalEvent<MarineSpawnZoneComponent, SignalReceivedEvent>(OnZoneSignal);
        SubscribeLocalEvent<MarineSpawnZoneComponent, MapInitEvent>(OnZoneInit);
        SubscribeLocalEvent<MarineGateComponent, MapInitEvent>(OnGateInit);
        SubscribeLocalEvent<MarineMissionConsoleComponent, MarineMissionStartMessage>(OnStart);
        SubscribeLocalEvent<MarineMissionConsoleComponent, BoundUIOpenedEvent>(OnUiOpened);
        SubscribeLocalEvent<MarineFlagpoleComponent, ActivateInWorldEvent>(OnFlagActivate);
    }

    public bool IsMissionStarted(string missionId)
    {
        var consoles = EntityQueryEnumerator<MarineMissionConsoleComponent>();
        while (consoles.MoveNext(out _, out var console))
        {
            if (console.MissionId == missionId && console.Started)
                return true;
        }

        return false;
    }

    private void OnZoneInit(Entity<MarineSpawnZoneComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.SpawnOnInit)
            TriggerZone(ent);
    }

    private void OnZoneSignal(Entity<MarineSpawnZoneComponent> ent, ref SignalReceivedEvent args)
    {
        if (args.Port != "Trigger")
            return;

        TriggerZone(ent);
    }

    public int TriggerZone(Entity<MarineSpawnZoneComponent> zone)
    {
        var xform = Transform(zone);
        var spawned = 0;

        for (var i = 0; i < zone.Comp.Count; i++)
        {
            var offset = new Vector2(_random.NextFloat(-zone.Comp.Spread, zone.Comp.Spread),
                _random.NextFloat(-zone.Comp.Spread, zone.Comp.Spread));
            var marine = Spawn(zone.Comp.Marine, xform.Coordinates.Offset(offset));

            if (TryComp<MarineComponent>(marine, out var marineComp))
                marineComp.MissionId = zone.Comp.MissionId;

            spawned++;
        }

        return spawned;
    }

    private void OnGateInit(Entity<MarineGateComponent> ent, ref MapInitEvent args)
    {
        var xform = Transform(ent);
        var rotation = xform.LocalRotation;

        for (var i = 1; i < ent.Comp.Length; i++)
        {
            var coords = xform.Coordinates.Offset(rotation.RotateVec(new Vector2(i, 0)));

            if (SegmentAt(ent.Comp, coords) != null)
                continue;

            var segment = Spawn(ent.Comp.SegmentProto, coords);
            _transform.SetLocalRotation(segment, rotation);
        }
    }

    private EntityUid? SegmentAt(MarineGateComponent gate, EntityCoordinates coords)
    {
        var map = _transform.ToMapCoordinates(coords);

        foreach (var (door, _) in _lookup.GetEntitiesInRange<DoorComponent>(map, 0.3f, LookupFlags.Static))
        {
            if (MetaData(door).EntityPrototype?.ID == gate.SegmentProto.Id)
                return door;
        }

        return null;
    }

    private void OnStart(EntityUid uid, MarineMissionConsoleComponent comp, MarineMissionStartMessage args)
    {
        StartConsole((uid, comp));
    }

    public int StartAllMissions(string? missionId = null)
    {
        var started = 0;
        var consoles = EntityQueryEnumerator<MarineMissionConsoleComponent>();
        while (consoles.MoveNext(out var uid, out var comp))
        {
            if (missionId != null && comp.MissionId != missionId)
                continue;

            if (StartConsole((uid, comp)))
                started++;
        }

        return started;
    }

    private bool StartConsole(Entity<MarineMissionConsoleComponent> ent)
    {
        if (ent.Comp.Started)
            return false;

        ent.Comp.Started = true;
        ent.Comp.NextWave = _timing.CurTime;
        _supply.InitMission(ent.Comp.MissionId, ent.Comp.StartCredits, ent.Comp.StartCreditsPerPlayer);

        var gates = EntityQueryEnumerator<MarineGateComponent>();
        while (gates.MoveNext(out var gateUid, out var gate))
        {
            if (gate.MissionId != ent.Comp.MissionId)
                continue;

            OpenDoor(gateUid);

            var gateXform = Transform(gateUid);
            var rotation = gateXform.LocalRotation;

            for (var i = 1; i < gate.Length; i++)
            {
                var coords = gateXform.Coordinates.Offset(rotation.RotateVec(new Vector2(i, 0)));

                if (SegmentAt(gate, coords) is { } segment)
                    OpenDoor(segment);
            }
        }

        var defenders = new List<Entity<MarineSpawnZoneComponent>>();
        var zoneQuery = EntityQueryEnumerator<MarineSpawnZoneComponent>();
        while (zoneQuery.MoveNext(out var zoneUid, out var zone))
        {
            if (zone.MissionId == ent.Comp.MissionId && zone.Group == ent.Comp.DefenderGroup)
                defenders.Add((zoneUid, zone));
        }

        // Cap initial defender zone triggers against MaxAliveNorthCombatants so start-of-war is dense (~42) without lag spike!
        var aliveNorthStart = 0;
        var nq = EntityQueryEnumerator<MarineComponent>();
        while (nq.MoveNext(out var mUid, out var mc))
        {
            if (mc.Team == "north" && !mc.Passive && !mc.BaseStaff && _mobState.IsAlive(mUid))
                aliveNorthStart++;
        }

        _random.Shuffle(defenders);
        var northBudget = Math.Max(0, MaxAliveNorthCombatants - aliveNorthStart);
        foreach (var defenderZone in defenders)
        {
            if (northBudget <= 0)
                break;

            northBudget -= TriggerZone(defenderZone);
        }

        // Opening South Assault Surge: push an immediate 16-marine assault wave out behind the staging gate!
        var openingSouthZones = new List<Entity<MarineSpawnZoneComponent>>();
        var szQuery = EntityQueryEnumerator<MarineSpawnZoneComponent>();
        while (szQuery.MoveNext(out var zUid, out var zone))
        {
            if (zone.MissionId == ent.Comp.MissionId && zone.Group == ent.Comp.ZoneGroup)
                openingSouthZones.Add((zUid, zone));
        }

        _random.Shuffle(openingSouthZones);
        var surgeBudget = 16;
        for (var i = 0; i < openingSouthZones.Count && surgeBudget > 0; i++)
        {
            var spawned = TriggerZone(openingSouthZones[i]);
            ent.Comp.Spawned += spawned;
            surgeBudget -= spawned;
        }

        // Activate Systemic DPRK War Commander (underground HQ until ALL 5 flags fall -> then physical Boss!) + South AI fallback
        DeployCommandersForMission(ent.Comp.MissionId, ent.Comp.ZoneGroup, _timing.CurTime);
        _nextSouthWaveAt = _timing.CurTime + TimeSpan.FromSeconds(18);
        _nextNorthWaveAt = _timing.CurTime + TimeSpan.FromSeconds(16);
        _announced60s = true;
        _announced15s = true;
        _chatManager.DispatchServerAnnouncement("ШТАБ: Ворота открыты! Начинается полномасштабный штурм Хаджина — захватить все 5 рубежей и уничтожить штаб КНА на юге!");

        UpdateUi(ent);
        return true;
    }

    private void DeployCommandersForMission(string missionId, string southGroup, TimeSpan now)
    {
        var map = MapId.Nullspace;
        var southSum = Vector2.Zero;
        var southCount = 0;

        var zoneQuery = EntityQueryEnumerator<MarineSpawnZoneComponent, TransformComponent>();
        while (zoneQuery.MoveNext(out _, out var zone, out var zx))
        {
            if (zone.MissionId == missionId && zone.Group == southGroup && zx.MapID != MapId.Nullspace)
            {
                map = zx.MapID;
                southSum += _transform.GetWorldPosition(zx);
                southCount++;
            }
        }

        if (map == MapId.Nullspace || southCount == 0)
            return;

        var southHq = southSum / southCount;
        var northHqWorld = GetDprkBaseWorldPos(map);
        _director.EnsureWarCommanders(map, southHq, northHqWorld, now);
    }

    private bool TryGetHajinGrid(out EntityUid gridUid, out MapId map)
    {
        if (_hajinGridUid is { } cached && Exists(cached))
        {
            var cx = Transform(cached);
            if (cx.MapID != MapId.Nullspace)
            {
                gridUid = cached;
                map = cx.MapID;
                return true;
            }
        }

        var flags = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
        while (flags.MoveNext(out _, out _, out var fx))
        {
            if (fx.MapID != MapId.Nullspace && fx.GridUid is { } g && Exists(g))
            {
                _hajinGridUid = g;
                gridUid = g;
                map = fx.MapID;
                return true;
            }
        }

        var lifts = EntityQueryEnumerator<MarineSupplyLiftComponent, TransformComponent>();
        while (lifts.MoveNext(out _, out _, out var lx))
        {
            if (lx.MapID != MapId.Nullspace && lx.GridUid is { } g && Exists(g))
            {
                _hajinGridUid = g;
                gridUid = g;
                map = lx.MapID;
                return true;
            }
        }

        gridUid = default;
        map = MapId.Nullspace;
        return false;
    }

    private Vector2 GetDprkBaseWorldPos(MapId fallbackMap)
    {
        if (TryGetHajinGrid(out var gridUid, out _))
            return _transform.ToMapCoordinates(new EntityCoordinates(gridUid, DprkBaseLocalPos)).Position;

        return DprkBaseLocalPos;
    }

    private void InitializeLivingBaseAndDprkFortress(TimeSpan now)
    {
        // Locate Hajin's actual MapGrid entity (immune to GameMapPrototype MaxRandomOffset=1000 & RandomRotation!)
        if (!TryGetHajinGrid(out var gridUid, out var map))
            return;

        _baseAndFortressInitialized = true;
        _director.SetTheaterGrid(gridUid, map);

        // 1. Populate the South Korean FOB Base with 12 lively Base Staff ("болванчики на базе") using EXACT grid-local coords!
        var baseCrew = new (string Proto, Vector2 LocalPos)[]
        {
            ("MobMarineBaseQuartermaster", new Vector2(-71.5f, 125.5f)),
            ("MobMarineBaseQuartermaster", new Vector2(-73.5f, 121.5f)),
            ("MobMarineBaseMedic", new Vector2(-71.5f, 113.5f)),
            ("MobMarineBaseMedic", new Vector2(-68.5f, 110.5f)),
            ("MobMarineBaseEngineer", new Vector2(-85.5f, 135.5f)),
            ("MobMarineBaseEngineer", new Vector2(-84.5f, 133.5f)),
            ("MobMarineBaseOfficer", new Vector2(-86.5f, 117.5f)),
            ("MobMarineBaseOfficer", new Vector2(-84.5f, 112.5f)),
            ("MobMarineBaseMarine", new Vector2(-71.5f, 135.5f)),
            ("MobMarineBaseMarine", new Vector2(-78.5f, 141.5f)),
            ("MobMarineBaseMarine", new Vector2(-78.5f, 124.5f)),
            ("MobMarineBaseMarine", new Vector2(-78.5f, 102.5f)),
        };

        foreach (var (proto, localPos) in baseCrew)
            SpawnOnHajinGrid(gridUid, localPos, proto);

        // 2. Transform the former Xeno Southern Compound (-103..-71, -62..-101) into a Fortified DPRK Military HQ Base!
        var baseProps = new (string Proto, Vector2 LocalPos)[]
        {
            // DPRK Banners at gate, yard & headquarters
            ("DPRKFlag", new Vector2(-85.5f, -62.5f)),
            ("DPRKFlag", new Vector2(-78.5f, -62.5f)),
            ("DPRKFlag", new Vector2(-95.5f, -62.5f)),
            ("DPRKFlag", new Vector2(-84.5f, -90.5f)),
            ("DPRKFlag", new Vector2(-78.5f, -90.5f)),
            ("DPRKFlag", new Vector2(-84.5f, -99.5f)),
            ("DPRKFlag", new Vector2(-78.5f, -99.5f)),
            // Floodlights illuminating the DPRK compound
            ("PoweredLEDLightPostSmall", new Vector2(-88.5f, -70.5f)),
            ("PoweredLEDLightPostSmall", new Vector2(-75.5f, -70.5f)),
            ("PoweredLEDLightPostSmall", new Vector2(-88.5f, -84.5f)),
            ("PoweredLEDLightPostSmall", new Vector2(-75.5f, -84.5f)),
            ("PoweredLEDLightPostSmall", new Vector2(-85.5f, -96.5f)),
            ("PoweredLEDLightPostSmall", new Vector2(-77.5f, -96.5f)),
            // Tactical climbable breastworks (wide open lanes between them so A* never clogs!)
            ("MarineBarricade", new Vector2(-87.5f, -67.5f)),
            ("MarineBarricade", new Vector2(-86.5f, -67.5f)),
            ("MarineBarricade", new Vector2(-78.5f, -67.5f)),
            ("MarineBarricade", new Vector2(-77.5f, -67.5f)),
            ("MarineBarricade", new Vector2(-84.5f, -80.5f)),
            ("MarineBarricade", new Vector2(-83.5f, -80.5f)),
            ("MarineBarricade", new Vector2(-79.5f, -80.5f)),
            ("MarineBarricade", new Vector2(-78.5f, -80.5f)),
            ("MarineBarricade", new Vector2(-85.5f, -93.5f)),
            ("MarineBarricade", new Vector2(-77.5f, -93.5f)),
            // HQ Command Tables & Military Armory/Supply Crates
            ("TableWood", new Vector2(-82.5f, -91.5f)),
            ("TableWood", new Vector2(-81.5f, -91.5f)),
            ("TableWood", new Vector2(-80.5f, -91.5f)),
            ("CrateWeaponSecure", new Vector2(-91.5f, -88.5f)),
            ("CrateArmoryRifle", new Vector2(-91.5f, -90.5f)),
            ("CrateFoodMRE", new Vector2(-72.5f, -88.5f)),
            ("CrateFoodMRE", new Vector2(-72.5f, -90.5f)),
        };

        foreach (var (proto, localPos) in baseProps)
            SpawnOnHajinGrid(gridUid, localPos, proto);

        // 3. Initial DPRK Fortress Garrison inside the newly fortified Southern Compound (y = -53 .. -99)!
        var initialNorthGarrison = new (string Proto, Vector2 LocalPos)[]
        {
            ("MobNorthKoreanGunner", new Vector2(-87.5f, -53.5f)),
            ("MobNorthKoreanSoldier", new Vector2(-82.5f, -54.5f)),
            ("MobNorthKoreanSoldier", new Vector2(-91.5f, -54.5f)),
            ("MobNorthKoreanElite", new Vector2(-84.5f, -69.5f)),
            ("MobNorthKoreanGunner", new Vector2(-78.5f, -69.5f)),
            ("MobNorthKoreanSoldier", new Vector2(-81.5f, -76.5f)),
            ("MobNorthKoreanOfficer", new Vector2(-81.5f, -86.5f)),
            ("MobNorthKoreanElite", new Vector2(-84.5f, -95.5f)),
            ("MobNorthKoreanElite", new Vector2(-78.5f, -95.5f)),
            ("MobNorthKoreanSoldier", new Vector2(-81.5f, -98.5f)),
        };

        foreach (var (proto, localPos) in initialNorthGarrison)
        {
            var uid = SpawnOnHajinGrid(gridUid, localPos, proto);
            if (TryComp<MarineComponent>(uid, out var mc))
            {
                mc.MissionId = "dday";
                mc.Alertness = 0.85f;
            }
        }
    }

    private EntityUid SpawnOnHajinGrid(EntityUid gridUid, Vector2 localPos, string proto)
    {
        return Spawn(proto, new EntityCoordinates(gridUid, localPos));
    }

    private void OnUiOpened(EntityUid uid, MarineMissionConsoleComponent comp, BoundUIOpenedEvent args)
    {
        Entity<MarineMissionConsoleComponent> ent = (uid, comp);

        UpdateUi(ent);
    }

    private void OpenDoor(EntityUid uid)
    {
        if (TryComp<DoorComponent>(uid, out var door))
            _door.TryOpen(uid, door, null, quiet: false);
    }

    private void UpdateUi(Entity<MarineMissionConsoleComponent> ent)
    {
        _ui.SetUiState(ent.Owner, MarineMissionUiKey.Key,
            new MarineMissionUiState(ent.Comp.Started, ent.Comp.Spawned, ent.Comp.Total));
    }

    private void OnFlagActivate(Entity<MarineFlagpoleComponent> flag, ref ActivateInWorldEvent args)
    {
        if (!HasComp<ActorComponent>(args.User) || !_reaction.IsSouthPlayer(args.User))
            return;

        if (TryBeginRaise(flag, args.User))
            _popup.PopupEntity("Вы начинаете поднимать флаг", args.User, args.User);
    }

    public bool TryBeginRaise(Entity<MarineFlagpoleComponent> flag, EntityUid marine)
    {
        if (flag.Comp.Raised || flag.Comp.Raiser != null)
            return false;

        flag.Comp.Raiser = marine;
        flag.Comp.RaiseEnd = _timing.CurTime + TimeSpan.FromSeconds(flag.Comp.RaiseTime);
        return true;
    }

    public bool TryBeginRecapture(Entity<MarineFlagpoleComponent> flag, EntityUid northSoldier)
    {
        if (!flag.Comp.Raised || flag.Comp.RecaptureRaiser != null)
            return false;

        var xform = Transform(flag);
        var flagPos = _transform.GetWorldPosition(xform);

        // North must clear South defenders within 6.0m before recapturing the flagpole!
        var coords = new MapCoordinates(flagPos, xform.MapID);
        foreach (var (mob, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, 6.0f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (!_mobState.IsAlive(mob))
                continue;

            if (HasComp<ActorComponent>(mob) && _reaction.IsSouthPlayer(mob))
                return false;

            if (TryComp<MarineComponent>(mob, out var mc) && mc.Team == "south" && !mc.Passive)
                return false;
        }

        flag.Comp.RecaptureRaiser = northSoldier;
        flag.Comp.RecaptureEnd = _timing.CurTime + TimeSpan.FromSeconds(flag.Comp.RecaptureTime);
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        // Initialize Living South Base Staff + Fortified DPRK Southern Base right on round start!
        if (_gameTicker.RunLevel == GameRunLevel.InRound && !_baseAndFortressInitialized)
            InitializeLivingBaseAndDprkFortress(now);

        // Real-war auto-start with 60-second prep countdown so players have time to gear up!
        if (_gameTicker.RunLevel == GameRunLevel.InRound && !IsMissionStarted("dday"))
        {
            if (_autoStartAt == TimeSpan.Zero)
            {
                _autoStartAt = now + TimeSpan.FromSeconds(60);
                if (!_announced60s)
                {
                    _announced60s = true;
                    _chatManager.DispatchServerAnnouncement("Боевая тревога! Штурм Хаджина начнётся автоматически через 60 секунд — успейте подготовить снаряжение!");
                }
            }
            else if (!_announced15s && (_autoStartAt - now).TotalSeconds <= 15.0)
            {
                _announced15s = true;
                _chatManager.DispatchServerAnnouncement("15 секунд до открытия ворот и начала штурма Хаджина!");
            }
            else if (now >= _autoStartAt)
            {
                _autoStartAt = now + TimeSpan.FromSeconds(60);
                StartAllMissions();
            }
        }

        var consoles = EntityQueryEnumerator<MarineMissionConsoleComponent>();
        while (consoles.MoveNext(out var uid, out var console))
        {
            if (!console.Started || console.Spawned >= console.Total || now < console.NextWave)
                continue;

            console.NextWave = now + TimeSpan.FromSeconds(console.WaveInterval);

            var zones = new List<Entity<MarineSpawnZoneComponent>>();
            var zoneQuery = EntityQueryEnumerator<MarineSpawnZoneComponent>();
            while (zoneQuery.MoveNext(out var zoneUid, out var zone))
            {
                if (zone.MissionId == console.MissionId && zone.Group == console.ZoneGroup)
                    zones.Add((zoneUid, zone));
            }

            _random.Shuffle(zones);

            // Cap initial console spawns cleanly so we never choke 2-core CPU with 60 extra bots at once
            var aliveSouthInit = 0;
            var sq = EntityQueryEnumerator<MarineComponent>();
            while (sq.MoveNext(out var mUid, out var mc))
            {
                if (mc.Team == "south" && !mc.Passive && !HasComp<ActorComponent>(mUid) && _mobState.IsAlive(mUid))
                    aliveSouthInit++;
            }

            var budget = Math.Min(Math.Min(console.BatchSize, console.Total - console.Spawned), Math.Max(0, MaxAliveSouthCombatants - aliveSouthInit));
            foreach (var zone in zones)
            {
                if (budget <= 0)
                    break;

                var count = TriggerZone(zone);
                console.Spawned += count;
                budget -= count;
            }

            UpdateUi((uid, console));
        }

        var flags = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
        while (flags.MoveNext(out var flagUid, out var flag, out var flagXform))
        {
            // A. South raising unraised flag
            if (!flag.Raised && flag.Raiser is { } raiser)
            {
                if (!Exists(raiser) || _mobState.IsIncapacitated(raiser))
                {
                    flag.Raiser = null;
                    continue;
                }

                var distance = (_transform.GetWorldPosition(raiser) - _transform.GetWorldPosition(flagXform)).Length();
                if (distance > 3.6f)
                {
                    flag.Raiser = null;
                    continue;
                }

                if (now >= flag.RaiseEnd)
                    CompleteRaise((flagUid, flag), flagXform, now);

                continue;
            }

            // B. North recapturing an undefended South-held flag!
            if (flag.Raised && flag.RecaptureRaiser is { } recapper)
            {
                if (!Exists(recapper) || _mobState.IsIncapacitated(recapper))
                {
                    flag.RecaptureRaiser = null;
                    continue;
                }

                var flagPos = _transform.GetWorldPosition(flagXform);
                var distance = (_transform.GetWorldPosition(recapper) - flagPos).Length();
                if (distance > 3.6f)
                {
                    flag.RecaptureRaiser = null;
                    continue;
                }

                // Contesting South unit within 4.5m interrupts recapture!
                var contested = false;
                var coords = new MapCoordinates(flagPos, flagXform.MapID);
                foreach (var (mob, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, 4.5f, LookupFlags.Dynamic | LookupFlags.Uncontained))
                {
                    if (!_mobState.IsAlive(mob))
                        continue;

                    if ((HasComp<ActorComponent>(mob) && _reaction.IsSouthPlayer(mob))
                        || (TryComp<MarineComponent>(mob, out var mc) && mc.Team == "south" && !mc.Passive))
                    {
                        contested = true;
                        break;
                    }
                }

                if (contested)
                {
                    flag.RecaptureRaiser = null;
                    continue;
                }

                if (now >= flag.RecaptureEnd)
                    CompleteRecapture((flagUid, flag), flagXform, now);
            }
        }

        ProcessPendingQrfWaves(now);

        // HQ Sitrep when South breaks through to the Nuclear Reactor!
        if (!_announcedReactorThreat && IsMissionStarted("dday")
            && _director.TryGetReactorState(out _, out _, out _, out var reactorThreat) && reactorThreat)
        {
            _announcedReactorThreat = true;
            _chatManager.DispatchServerAnnouncement("ШТАБ: Передовые отряды прорвались к ядерному реактору КНА! Ожидайте яростную контратаку элиты!");
        }

        if (_nextSouthWaveAt != TimeSpan.Zero && now >= _nextSouthWaveAt)
        {
            _nextSouthWaveAt = now + TimeSpan.FromSeconds(18);
            RunDynamicTerritoryWarWave(now, spawnSouth: true, spawnNorth: false);
        }

        if (_nextNorthWaveAt != TimeSpan.Zero && now >= _nextNorthWaveAt)
        {
            var captured = CountCapturedFlags("dday");
            // Fierce relentless DPRK tempo across the entire war (only slightly slower at final stronghold; stops once Boss General is killed!)
            var northInterval = captured switch
            {
                0 => 16f,
                1 => 18f,
                2 => 20f,
                3 => 22f,
                _ => 25f,
            };
            _nextNorthWaveAt = now + TimeSpan.FromSeconds(northInterval);
            if (!_director.IsNorthCommanderDefeated)
                RunDynamicTerritoryWarWave(now, spawnSouth: false, spawnNorth: true);
        }
    }

    private int CountCapturedFlags(string missionId)
    {
        var count = 0;
        var q = EntityQueryEnumerator<MarineFlagpoleComponent>();
        while (q.MoveNext(out _, out var fl))
        {
            if (fl.MissionId == missionId && fl.Raised)
                count++;
        }

        return count;
    }

    private void CompleteRecapture(Entity<MarineFlagpoleComponent> flag, TransformComponent xform, TimeSpan now)
    {
        flag.Comp.Raised = false;
        flag.Comp.RecaptureRaiser = null;
        flag.Comp.Raiser = null;
        _appearance.SetData(flag, MarineFlagVisuals.Raised, false);

        _chatManager.DispatchServerAnnouncement("ШТАБ: Северяне отбили рубеж! Флаг КНА снова поднят — отрядам Юга вернуть точку!");
    }

    private void RunDynamicTerritoryWarWave(TimeSpan now, bool spawnSouth, bool spawnNorth)
    {
        // Locate active mission
        string? missionId = null;
        var southGroup = "landing";
        var consoles = EntityQueryEnumerator<MarineMissionConsoleComponent>();
        while (consoles.MoveNext(out _, out var c))
        {
            if (c.Started)
            {
                missionId = c.MissionId;
                southGroup = c.ZoneGroup;
                break;
            }
        }

        if (missionId == null)
            return;

        var map = MapId.Nullspace;
        var capturedFlags = new List<(int Order, Vector2 Pos, EntityCoordinates Coords)>();
        var northFlags = new List<(int Order, Vector2 Pos)>();

        var flagQuery = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
        while (flagQuery.MoveNext(out _, out var fl, out var fx))
        {
            if (fl.MissionId != missionId || fx.MapID == MapId.Nullspace)
                continue;

            map = fx.MapID;
            var p = _transform.GetWorldPosition(fx);
            if (fl.Raised)
                capturedFlags.Add((fl.Order, p, fx.Coordinates));
            else
                northFlags.Add((fl.Order, p));
        }

        if (map == MapId.Nullspace)
            return;

        capturedFlags.Sort((a, b) => a.Order.CompareTo(b.Order));
        northFlags.Sort((a, b) => a.Order.CompareTo(b.Order));

        // South base spawn zones
        var southBaseZones = new List<Entity<MarineSpawnZoneComponent>>();
        var zoneQuery = EntityQueryEnumerator<MarineSpawnZoneComponent>();
        while (zoneQuery.MoveNext(out var zUid, out var zone))
        {
            if (zone.MissionId == missionId && zone.Group == southGroup)
                southBaseZones.Add((zUid, zone));
        }

        // North main military base & HQ coordinate (converted accurately from Hajin grid-local coords!)
        var northBasePos = GetDprkBaseWorldPos(map);

        // Count current alive combatants on both sides to keep high meatgrinder density with smooth TPS!
        var aliveNorth = 0;
        var aliveSouth = 0;
        var mQuery = EntityQueryEnumerator<MarineComponent>();
        while (mQuery.MoveNext(out var uid, out var m))
        {
            if (m.Passive || m.BaseStaff || m.Static || !_mobState.IsAlive(uid))
                continue;

            if (m.Team == "north")
                aliveNorth++;
            else if (m.Team == "south" && !HasComp<ActorComponent>(uid))
                aliveSouth++;
        }

        // Re-verify War Commanders (North runs Systemically until all flags fall; South AI runs if no human Officer!)
        if (southBaseZones.Count > 0)
            _director.EnsureWarCommanders(map, _transform.GetWorldPosition(southBaseZones[0]), northBasePos, now);

        // 1. NORTH REINFORCEMENTS — distributed across ALL unraised flags + West/Center/East DPRK exits!
        if (spawnNorth && !_director.IsNorthCommanderDefeated)
        {
            var northDesired = Math.Max(4, 8 - capturedFlags.Count / 2);
            var northToSpawn = Math.Min(northDesired, Math.Max(0, MaxAliveNorthCombatants - aliveNorth));

            // Build balanced multi-lane spawn points (unraised flags + West/Center/East DPRK exits)
            var northSpawnOrigins = new List<Vector2>();
            for (var f = 0; f < northFlags.Count; f++)
                northSpawnOrigins.Add(northFlags[f].Pos);

            if (TryGetHajinGrid(out var gridUid, out _))
            {
                for (var l = 0; l < DprkLaneSpawnLocals.Length; l++)
                    northSpawnOrigins.Add(_transform.ToMapCoordinates(new EntityCoordinates(gridUid, DprkLaneSpawnLocals[l])).Position);
            }
            else
            {
                northSpawnOrigins.Add(northBasePos);
            }

            // Pick a cohesive 2-3 lane spread per wave so arriving troops form clean 3-4 soldier squads per lane!
            var waveOffset = _random.Next(0, Math.Max(1, northSpawnOrigins.Count));
            for (var i = 0; i < northToSpawn; i++)
            {
                var laneSlot = (waveOffset + (i / 3)) % northSpawnOrigins.Count;
                var origin = northSpawnOrigins[laneSlot];

                var roll = _random.NextFloat();
                var proto = roll < 0.24f
                    ? "MobNorthKoreanElite"
                    : roll < 0.38f
                        ? "MobNorthKoreanGunner"
                        : roll < 0.46f
                            ? "MobNorthKoreanOfficer"
                            : "MobNorthKoreanSoldier";

                SpawnNorthReinforcement(map, origin, proto, missionId, now);
            }
        }

        // 2. SOUTH REINFORCEMENTS — spawn cleanly at South Base West/Center/East staging zones (NEVER on flagpoles or parachutes!)
        if (spawnSouth && southBaseZones.Count > 0)
        {
            var southDesired = Math.Max(4, 6 - capturedFlags.Count / 3);
            var southToSpawn = Math.Min(southDesired, Math.Max(0, MaxAliveSouthCombatants - aliveSouth));
            var zoneOffset = _random.Next(0, southBaseZones.Count);

            for (var i = 0; i < southToSpawn; i++)
            {
                // Spread across West/Center/East South staging zones in cohesive 2-3 marine fireteam clusters!
                var baseZone = southBaseZones[(zoneOffset + (i / 2)) % southBaseZones.Count];
                var zoneXform = Transform(baseZone);
                var zoneWorld = _transform.GetWorldPosition(zoneXform);
                var freeOffset = FindFreeOffset(map, zoneWorld, 0.7f, 2.2f);
                var marine = Spawn("MobMarine", zoneXform.Coordinates.Offset(freeOffset));
                if (TryComp<MarineComponent>(marine, out var mc))
                    mc.MissionId = missionId;
            }
        }
    }

    private Vector2 FindFreeOffset(MapId map, Vector2 origin, float minR, float maxR)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var angle = _random.NextFloat(0f, MathF.Tau);
            var radius = _random.NextFloat(minR, maxR);
            var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            var box = Box2.CenteredAround(origin + offset, new Vector2(0.65f, 0.65f));
            if (!_physics.GetCollidingEntities(map, in box).Any())
                return offset;
        }

        return Vector2.Zero;
    }

    private void SpawnNorthReinforcement(MapId map, Vector2 origin, string proto, string missionId, TimeSpan now)
    {
        // Keep 3.5-6.5m clearance so defenders NEVER spawn directly on top of a flagpole!
        var spawnPos = origin + FindFreeOffset(map, origin, 3.5f, 6.5f);
        if (!_maps.TryFindGridAt(map, spawnPos, out var gridUid, out var grid))
            return;

        var coords = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, spawnPos));
        var unit = Spawn(proto, coords);
        if (TryComp<MarineComponent>(unit, out var mComp))
        {
            mComp.MissionId = missionId;
            mComp.IsQrfUnit = true;
            mComp.Alertness = 1f;
        }
    }

    private void ProcessPendingQrfWaves(TimeSpan now)
    {
        for (var i = _qrfWaves.Count - 1; i >= 0; i--)
        {
            var wave = _qrfWaves[i];
            if (now < wave.SpawnAt)
                continue;

            _qrfWaves.RemoveAt(i);

            // Count alive North mobile combatants so we maintain smooth 30 TPS & balanced intensity
            var aliveNorth = 0;
            var marineQuery = EntityQueryEnumerator<MarineComponent>();
            while (marineQuery.MoveNext(out var uid, out var m))
            {
                if (m.Team == "north" && !m.Passive && !m.Static && _mobState.IsAlive(uid))
                    aliveNorth++;
            }

            var budget = Math.Max(0, MaxAliveNorthCombatants - aliveNorth);
            if (budget <= 0)
                continue;

            var prototypes = new List<string>(wave.Count);
            for (var p = 0; p < wave.Count; p++)
            {
                if (p == 0 || (p == 1 && wave.FlagOrder >= 1))
                    prototypes.Add("MobNorthKoreanElite");
                else if (p == 2 && wave.Count >= 4)
                    prototypes.Add("MobNorthKoreanGunner");
                else
                    prototypes.Add("MobNorthKoreanSoldier");
            }

            var toSpawn = Math.Min(prototypes.Count, budget);
            var baseAngle = _random.NextFloat(0f, MathF.Tau);

            for (var s = 0; s < toSpawn; s++)
            {
                var spawnPos = wave.SpawnOrigin;
                var foundSpot = false;

                for (var attempt = 0; attempt < 8 && !foundSpot; attempt++)
                {
                    var angle = baseAngle + MathF.Tau * s / Math.Max(1, toSpawn) + _random.NextFloat(-0.35f, 0.35f);
                    var radius = _random.NextFloat(2.0f, 5.0f);
                    var cand = wave.SpawnOrigin + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
                    var box = Box2.CenteredAround(cand, new Vector2(0.65f, 0.65f));
                    if (!_physics.GetCollidingEntities(wave.Map, in box).Any())
                    {
                        spawnPos = cand;
                        foundSpot = true;
                    }
                }

                EntityCoordinates spawnCoords;
                if (_maps.TryFindGridAt(wave.Map, spawnPos, out var gridUid, out var grid))
                    spawnCoords = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, spawnPos));
                else
                    continue;

                var unit = Spawn(prototypes[s], spawnCoords);
                if (TryComp<MarineComponent>(unit, out var mComp))
                {
                    mComp.MissionId = wave.MissionId;
                    mComp.IsQrfUnit = true;
                    mComp.Alertness = 1f;
                    mComp.HeardPoint = wave.TargetFlagPos;
                    mComp.HeardUntil = now + TimeSpan.FromSeconds(50);
                }
            }
        }
    }

    private void CompleteRaise(Entity<MarineFlagpoleComponent> flag, TransformComponent xform, TimeSpan now)
    {
        flag.Comp.Raised = true;
        flag.Comp.Raiser = null;
        flag.Comp.RaisedAt = now;
        _appearance.SetData(flag, MarineFlagVisuals.Raised, true);

        var players = _supply.PlayerScale();
        var raw = (flag.Comp.Reward + flag.Comp.RewardPerPlayer * players) * (1f + flag.Comp.OrderBonus * flag.Comp.Order);
        var reward = (int) (MathF.Round(raw / 10f) * 10f);
        _supply.AddCredits(flag.Comp.MissionId, reward);
        _chatManager.DispatchServerAnnouncement(Loc.GetString("marine-flag-reward",
            ("credits", reward),
            ("balance", _supply.GetCredits(flag.Comp.MissionId))));

        var flagPos = _transform.GetWorldPosition(xform);
        // Deploy bonus South reinforcements at South Base staging zones (NEVER parachute onto flagpoles!)
        var southZones = new List<Entity<MarineSpawnZoneComponent>>();
        var szQuery = EntityQueryEnumerator<MarineSpawnZoneComponent>();
        while (szQuery.MoveNext(out var zUid, out var zone))
        {
            if (zone.MissionId == flag.Comp.MissionId && zone.Group == "landing")
                southZones.Add((zUid, zone));
        }

        var aliveSouth = 0;
        var sq = EntityQueryEnumerator<MarineComponent>();
        while (sq.MoveNext(out var mUid, out var mc))
        {
            if (mc.Team == "south" && !mc.Passive && !mc.BaseStaff && !HasComp<ActorComponent>(mUid) && _mobState.IsAlive(mUid))
                aliveSouth++;
        }

        var count = Math.Min(flag.Comp.ReinforcementCount, Math.Max(0, MaxAliveSouthCombatants - aliveSouth));
        if (southZones.Count > 0 && count > 0)
        {
            var startIdx = _random.Next(0, southZones.Count);
            for (var i = 0; i < count; i++)
            {
                var baseZone = southZones[(startIdx + i) % southZones.Count];
                var zx = Transform(baseZone);
                var offset = FindFreeOffset(zx.MapID, _transform.GetWorldPosition(zx), 0.7f, 2.2f);
                var marine = Spawn("MobMarine", zx.Coordinates.Offset(offset));
                if (TryComp<MarineComponent>(marine, out var mc))
                    mc.MissionId = flag.Comp.MissionId;
            }
        }

        // Check if ALL flags on the map are now captured -> unleash the Physical DPRK War Commander Boss at DPRK HQ!
        var remainingUnraised = 0;
        var allFlags = EntityQueryEnumerator<MarineFlagpoleComponent>();
        while (allFlags.MoveNext(out _, out var f))
        {
            if (f.MissionId == flag.Comp.MissionId && !f.Raised)
                remainingUnraised++;
        }

        if (remainingUnraised == 0)
        {
            _director.DeployNorthBossCommander(xform.MapID, GetDprkBaseWorldPos(xform.MapID), now);
        }

        ScheduleNorthQrfCounterAttack(flag, flagPos, xform.MapID, now);
    }

    private void ScheduleNorthQrfCounterAttack(Entity<MarineFlagpoleComponent> capturedFlag, Vector2 capturedPos, MapId map, TimeSpan now)
    {
        if (_director.IsNorthCommanderDefeated)
            return;

        // Spawn North QRF from the next unraised defense line (or DPRK Fortress Base on final push!)
        Vector2? nextLine = null;
        var bestOrder = int.MaxValue;
        var flags = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
        while (flags.MoveNext(out _, out var otherFlag, out var otherXform))
        {
            if (otherFlag.Raised || otherFlag.MissionId != capturedFlag.Comp.MissionId || otherXform.MapID != map)
                continue;

            if (otherFlag.Order < bestOrder)
            {
                bestOrder = otherFlag.Order;
                nextLine = _transform.GetWorldPosition(otherXform);
            }
        }

        nextLine ??= GetDprkBaseWorldPos(map);

        // Ferocious 5-7 troop DPRK QRF counter-attack wave to contest every captured point!
        var qrfSize = _random.Next(5, 8);

        _qrfWaves.Add(new PendingQrfWave
        {
            MissionId = capturedFlag.Comp.MissionId,
            Map = map,
            SpawnOrigin = nextLine.Value,
            TargetFlagPos = capturedPos,
            FlagOrder = capturedFlag.Comp.Order,
            Count = qrfSize,
            SpawnAt = now + TimeSpan.FromSeconds(4.0),
        });
    }

    private void DropMarine(string proto, EntityCoordinates coords, string missionId, TimeSpan now)
    {
        var marine = Spawn(proto, coords);

        if (TryComp<MarineComponent>(marine, out var marineComp))
            marineComp.MissionId = missionId;

        var chute = EnsureComp<MarineParachuteComponent>(marine);
        chute.Start = now;
        Dirty(marine, chute);

        var canopy = Spawn("MarineParachuteCanopy", coords);
        if (TryComp<MarineParachuteComponent>(canopy, out var canopyChute))
        {
            canopyChute.Start = now;
            Dirty(canopy, canopyChute);
        }
    }
}

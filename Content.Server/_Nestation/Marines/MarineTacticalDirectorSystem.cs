// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server._Nestation.Acv30;
using Content.Server._Nestation.Firefight;
using Content.Server._Nestation.SupportStrike;
using Content.Server._NeStation.Marine;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Light.Components;
using Content.Server.Light.EntitySystems;
using Content.Shared._Nestation.Firefight;
using Content.Shared._Nestation.Reactor;
using Content.Shared._Nestation.SupportStrike;
using Content.Shared.Access.Systems;
using Content.Shared.Camera;
using Content.Shared.Chat;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion.Components;
using Content.Shared.FixedPoint;
using Content.Shared.GameTicking;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Components.Effects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineTacticalDirectorSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private MarineReactionSystem _reaction = default!;
    [Dependency] private SharedIdCardSystem _idCards = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private ExpendableLightSystem _expendable = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private MarineMapSystem _marineMap = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private HearingProtectionSystem _hearingProt = default!;
    [Dependency] private ConcussionSystem _concussion = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private const int MaxAcousticEvents = 64;
    private const int MaxSquadSize = 5;
    private const float SquadJoinRadius = 15f;
    private const float ContactExpireSeconds = 26f;
    private const float CoverReserveRadius = 1.15f;

    // Wall-verified Hajin grid-local corridor waypoints (converted via LocalToWorld so random map offset/rotation NEVER breaks them!)
    private static readonly Vector2[] SouthWestLaneLocal =
    {
        new(-114f, 72f),
        new(-114f, 52f),
        new(-110f, 18f),
        new(-118f, 4f),
        new(-112f, -18f),
        new(-112f, -52f),
        new(-88f, -72f),
    };

    private static readonly Vector2[] SouthEastLaneLocal =
    {
        new(-56f, 72f),
        new(-56f, 52f),
        new(-52.5f, 34.5f),
        new(-56f, 18f),
        new(-56f, -18f),
        new(-64f, -52f),
        new(-78f, -72f),
    };

    private static readonly Vector2[] SouthCenterLaneLocal =
    {
        new(-85.5f, 73.5f),
        new(-85f, 52f),
        new(-87.5f, 32.5f),
        new(-86f, 4f),
        new(-86f, -18f),
        new(-87.5f, -51.5f),
        new(-81.5f, -88f),
    };

    private static readonly Vector2[] NorthWestLaneLocal =
    {
        new(-112f, -52f),
        new(-112f, -18f),
        new(-118f, 4f),
        new(-110f, 18f),
        new(-114f, 52f),
        new(-110f, 72f),
    };

    private static readonly Vector2[] NorthEastLaneLocal =
    {
        new(-64f, -52f),
        new(-56f, -18f),
        new(-56f, 18f),
        new(-52.5f, 34.5f),
        new(-56f, 52f),
        new(-62f, 72f),
    };

    private static readonly Vector2[] NorthCenterLaneLocal =
    {
        new(-81.5f, -72f),
        new(-87.5f, -51.5f),
        new(-86f, -18f),
        new(-87.5f, 32.5f),
        new(-85.5f, 73.5f),
    };

    private static readonly SoundPathSpecifier MortarLaunchSound = new("/Audio/_Nestation/War/mortar_fire.ogg");
    private static readonly SoundPathSpecifier MortarWhistleSound = new("/Audio/_Nestation/War/mortar_falling.ogg");
    private static readonly SoundPathSpecifier OfficerWhistleSound = new("/Audio/Items/Whistle/trench_whistle_1.ogg");
    private static readonly SoundPathSpecifier BreachBeepSound = new("/Audio/Machines/Nuke/general_beep.ogg");
    private static readonly SoundPathSpecifier FlareGunSound = new("/Audio/Weapons/Guns/Gunshots/flaregun.ogg");
    private static readonly SoundCollectionSpecifier DeathAgonyScreams = new("MaleScreams");
    private static readonly SoundCollectionSpecifier DeathAgonyGasps = new("MaleDeathGasp");
    private static readonly SoundPathSpecifier[] DistantWarSounds =
    {
        new("/Audio/Effects/explosionfar.ogg"),
        new("/Audio/_Nestation/War/ak_farfire.ogg"),
        new("/Audio/_Nestation/War/rifle_farfire1.ogg"),
        new("/Audio/_Nestation/War/rifle_farfire2.ogg"),
    };

    private readonly AcousticEvent[] _acoustics = new AcousticEvent[MaxAcousticEvents];
    private int _acousticHead;
    private int _acousticCount;

    private readonly Dictionary<string, Dictionary<EntityUid, TacticalContact>> _intel = new();
    private readonly List<TacticalHazard> _hazards = new();
    private readonly List<(Vector2 Pos, MapId Map)> _smokeCache = new(32);
    private readonly List<ActiveMortarSalvo> _mortars = new();
    private readonly List<ActiveBreachCharge> _breachCharges = new();
    private readonly List<FieldStrongpoint> _strongpoints = new();
    private int _nextStrongpointId = 1;
    private readonly Dictionary<int, MarineSquad> _squads = new();
    private readonly Dictionary<EntityUid, (MapId Map, Vector2 Pos, TimeSpan Until)> _coverReservations = new();
    private readonly Dictionary<string, List<(Vector2 Pos, MapId Map, TimeSpan Time)>> _recentComms = new();

    private int _nextSquadId = 1;
    private TimeSpan _nextHazardScan;
    private TimeSpan _nextSquadUpdate;
    private TimeSpan _nextIntelPrune;
    private TimeSpan _nextNorthMortarGlobal;
    private TimeSpan _nextSouthMortarGlobal;

    // War Commanders (North runs SYSTEMICALLY from underground HQ until ALL flags are captured -> then spawns physically as Final Boss!)
    private EntityUid? _northCommander;
    private EntityUid? _southCommander;
    private bool _northCommanderSystemActive;
    private bool _northCommanderSpawned;
    private bool _northCommanderDefeated;
    private bool _southCommanderSpawned;
    private bool _southAiCommanding;
    private MapId _theaterMap = MapId.Nullspace;
    private EntityUid? _theaterGrid;
    private Vector2 _northBasePos = new(-81.5f, -91.5f);
    private TimeSpan _northCmdPenaltyUntil;
    private TimeSpan _nextCommanderTick;
    private TimeSpan _nextSystemNorthShout;
    private TimeSpan _nextTacMapDraw;
    private TimeSpan _nextMapOrderAck;
    private TimeSpan _nextIllumFlareAt;
    private TimeSpan _nextAmbientWarSoundAt;
    private TimeSpan _nextDeathScreamAt;

    public void SetTheaterGrid(EntityUid gridUid, MapId map)
    {
        _theaterGrid = gridUid;
        _theaterMap = map;
    }

    public bool IsInsideSouthBase(Vector2 worldPos)
    {
        if (_theaterGrid is not { } gridUid || !Exists(gridUid))
            return false;

        var local = Vector2.Transform(worldPos, _transform.GetInvWorldMatrix(gridUid));
        return local.Y >= 95f;
    }

    public Vector2? LocalToWorld(Vector2 localPos)
    {
        if (_theaterGrid is not { } gridUid || !Exists(gridUid))
            return null;

        return _transform.ToMapCoordinates(new EntityCoordinates(gridUid, localPos)).Position;
    }

    public Vector2? WorldToLocal(Vector2 worldPos)
    {
        if (_theaterGrid is not { } gridUid || !Exists(gridUid))
            return null;

        return Vector2.Transform(worldPos, _transform.GetInvWorldMatrix(gridUid));
    }

    public bool IsNorthCommanderDefeated => _northCommanderDefeated;
    public bool IsNorthBossSpawned => _northCommanderSpawned;

    // Reactor & Theater awareness cache
    private Vector2? _reactorPos;
    private MapId _reactorMap = MapId.Nullspace;
    private bool _reactorDooming;
    private bool _reactorUnderThreat;

    // Per-tick CPU budgets (tuned for 75+ active infantry without XenoBrain overhead!)
    private int _pathRequestsThisTick;
    private TimeSpan _lastPathTickTime;
    private const int MaxPathRequestsPerTick = 6;

    private int _coverEvalsThisTick;
    private TimeSpan _lastCoverTickTime;
    private const int MaxCoverEvalsPerTick = 6;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Reset());
        SubscribeLocalEvent<EntitySpokeEvent>(OnEntitySpoke);
        SubscribeLocalEvent<PlayerTacticalMapStrokeEvent>(OnPlayerMapStroke);
    }

    private void OnPlayerMapStroke(PlayerTacticalMapStrokeEvent ev)
    {
        if (!Exists(ev.Officer) || !_mobState.IsAlive(ev.Officer) || !_reaction.IsSouthPlayer(ev.Officer))
            return;

        var now = _timing.CurTime;
        var strokeLen = (ev.WorldEnd - ev.WorldStart).Length();
        if (strokeLen < 1.5f)
            return;

        // Assign up to 2 closest free South AI squads to execute the Officer's drawn tactical map order!
        var candidates = new List<(MarineSquad Squad, float Dist)>();
        foreach (var sq in _squads.Values)
        {
            if (sq.Team != "south" || sq.Map != ev.Map || sq.Members.Count == 0 || sq.Order == MarineSquadOrder.EscortCommander)
                continue;

            candidates.Add((sq, (sq.Anchor - ev.WorldEnd).Length()));
        }

        if (candidates.Count == 0)
            return;

        candidates.Sort((a, b) => a.Dist.CompareTo(b.Dist));

        // Color 1 = Red (suppress / pincer threat), Color 2 = Purple (flank), Color 0/3 = Black/White (assault / move to target)
        var cmdKind = ev.Color == 1
            ? PlayerCommandKind.Suppress
            : PlayerCommandKind.Attack;
        var duration = ev.Color == 1 ? 30f : 45f;
        var dir = Vector2.Normalize(ev.WorldEnd - ev.WorldStart);

        EntityUid? ackResponder = null;
        var assigned = Math.Min(2, candidates.Count);
        for (var i = 0; i < assigned; i++)
        {
            var sq = candidates[i].Squad;
            sq.PlayerCommander = ev.Officer;
            sq.PlayerOrder = cmdKind;
            sq.PlayerOrderPos = ev.WorldEnd;
            sq.PlayerOrderDir = dir;
            sq.PlayerOrderUntil = now + TimeSpan.FromSeconds(duration);
            sq.ObjectivePos = ev.WorldEnd;
            sq.NextOrderEval = now;

            if (ev.Color == 2)
                sq.FlankSide = i == 0 ? 1 : -1;

            if (ackResponder == null && sq.Leader is { } ldr)
                ackResponder = ldr;
        }

        if (now >= _nextMapOrderAck && ackResponder is { } resp && TryComp<MarineComponent>(resp, out var rComp))
        {
            _nextMapOrderAck = now + TimeSpan.FromSeconds(3.0);
            TrySayTactical(resp, rComp, TacticalCommsKind.MapOrderAck, ev.WorldEnd, now, urgent: true);
        }
    }

    private void Reset()
    {
        _acousticHead = 0;
        _acousticCount = 0;
        _intel.Clear();
        _hazards.Clear();
        _smokeCache.Clear();
        _mortars.Clear();
        _breachCharges.Clear();
        _strongpoints.Clear();
        _nextStrongpointId = 1;
        _squads.Clear();
        _coverReservations.Clear();
        _recentComms.Clear();
        _nextSquadId = 1;
        _northCommander = null;
        _southCommander = null;
        _northCommanderSystemActive = false;
        _northCommanderSpawned = false;
        _northCommanderDefeated = false;
        _southCommanderSpawned = false;
        _southAiCommanding = false;
        _theaterMap = MapId.Nullspace;
        _theaterGrid = null;
        _northBasePos = new Vector2(-81.5f, -91.5f);
        _northCmdPenaltyUntil = TimeSpan.Zero;
        _nextCommanderTick = TimeSpan.Zero;
        _nextSystemNorthShout = TimeSpan.Zero;
        _nextTacMapDraw = TimeSpan.Zero;
        _nextMapOrderAck = TimeSpan.Zero;
        _nextIllumFlareAt = TimeSpan.Zero;
        _nextAmbientWarSoundAt = TimeSpan.Zero;
        _nextDeathScreamAt = TimeSpan.Zero;
        _reactorPos = null;
        _reactorMap = MapId.Nullspace;
        _reactorDooming = false;
        _reactorUnderThreat = false;
        _nextHazardScan = TimeSpan.Zero;
        _nextSquadUpdate = TimeSpan.Zero;
        _nextIntelPrune = TimeSpan.Zero;
        _nextNorthMortarGlobal = TimeSpan.Zero;
        _nextSouthMortarGlobal = TimeSpan.Zero;
    }

    public bool TryConsumePathBudget(TimeSpan now)
    {
        if (now != _lastPathTickTime)
        {
            _lastPathTickTime = now;
            _pathRequestsThisTick = 0;
        }

        if (_pathRequestsThisTick >= MaxPathRequestsPerTick)
            return false;

        _pathRequestsThisTick++;
        return true;
    }

    public bool TryConsumeCoverBudget(TimeSpan now)
    {
        if (now != _lastCoverTickTime)
        {
            _lastCoverTickTime = now;
            _coverEvalsThisTick = 0;
        }

        if (_coverEvalsThisTick >= MaxCoverEvalsPerTick)
            return false;

        _coverEvalsThisTick++;
        return true;
    }

    /// <summary>
    /// Fast zero-allocation smoke line-of-sight check using cached smoke positions (refreshed every 0.25s).
    /// Eliminates thousands of spatial physics lookups per second!
    /// </summary>
    public bool IsOccludedBySmokeCached(Vector2 from, Vector2 to, MapId map)
    {
        if (_smokeCache.Count == 0)
            return false;

        var delta = to - from;
        var lenSq = delta.LengthSquared();
        if (lenSq < 2.2f * 2.2f)
            return false;

        var len = MathF.Sqrt(lenSq);
        var invLenSq = 1f / lenSq;
        const float smokeRadiusSq = 1.55f * 1.55f;
        var hits = 0;

        for (var i = 0; i < _smokeCache.Count; i++)
        {
            var (sPos, sMap) = _smokeCache[i];
            if (sMap != map)
                continue;

            var ap = sPos - from;
            var t = Vector2.Dot(ap, delta) * invLenSq;
            if (t <= 0.08f || t >= 0.94f)
                continue;

            var closest = from + delta * t;
            if ((sPos - closest).LengthSquared() <= smokeRadiusSq)
            {
                hits++;
                if (hits >= 2 || len > 4.5f)
                    return true;
            }
        }

        return false;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        UpdateMortarSalvos(now);
        UpdateBreachCharges(now);

        if (now >= _nextHazardScan)
        {
            _nextHazardScan = now + TimeSpan.FromSeconds(0.25);
            ScanHazardsAndReactor(now);
        }

        if (now >= _nextIntelPrune)
        {
            _nextIntelPrune = now + TimeSpan.FromSeconds(1.2);
            PruneIntelAndReservations(now);
        }

        if (now >= _nextSquadUpdate)
        {
            _nextSquadUpdate = now + TimeSpan.FromSeconds(0.65);
            UpdateSquads(now);
        }

        if (now >= _nextCommanderTick)
        {
            _nextCommanderTick = now + TimeSpan.FromSeconds(3.2);
            UpdateWarCommanders(now);
            UpdateIlluminationFlares(now);
            UpdateAmbientWarAudio(now);
        }
    }

    public void TriggerBlastShockwave(Vector2 blastPos, MapId map, float maxRadius, float kickStrength, TimeSpan now)
    {
        var coords = new MapCoordinates(blastPos, map);
        foreach (var (mob, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, maxRadius, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (!_mobState.IsAlive(mob))
                continue;

            var mobPos = _transform.GetWorldPosition(mob);
            var dist = (mobPos - blastPos).Length();
            if (dist > maxRadius)
                continue;

            var intensity = Math.Clamp(1f - dist / maxRadius, 0.1f, 1f);

            // Players: physical screen shockwave shake + blast concussion blur + ear ringing/muffle + close blast knockdown!
            // NOTE: Tactical headsets soften shockwave ringing (0.68x) instead of granting 100% immunity!
            if (HasComp<ActorComponent>(mob))
            {
                _recoil.KickCamera(mob, _random.NextAngle().ToVec() * (kickStrength * intensity));

                if (dist <= maxRadius * 0.78f)
                {
                    var protScale = _hearingProt.IsProtected(mob) ? 0.68f : 1.0f;

                    // Real blast concussion (eye blur + ringing via ConcussionSystem)
                    _concussion.Apply(mob, 0.50f + intensity * 0.50f, 3.0f + intensity * 4.5f);

                    // Real ear ringing + world audio muffling (-14 dB via client EarRingingSystem)
                    var ring = EnsureComp<EarRingingComponent>(mob);
                    var ringDur = TimeSpan.FromSeconds((2.8f + intensity * 4.2f) * protScale);
                    var targetUntil = now + ringDur;
                    if (ring.Until < targetUntil)
                        ring.Until = targetUntil;
                    ring.Strength = MathF.Max(ring.Strength, (0.55f + intensity * 0.45f) * protScale);
                    Dirty(mob, ring);

                    if (intensity >= 0.32f)
                        _popup.PopupEntity("Контузия от взрыва! Звенит в ушах!", mob, mob);
                }

                if (dist <= 4.2f)
                    _standing.Down(mob, playSound: false, dropHeldItems: false);

                continue;
            }

            // Bots: realistic shellshock / loss of aim & morale after grenades/mortars/C4!
            if (TryComp<MarineComponent>(mob, out var mc) && !mc.Passive && dist <= maxRadius * 0.68f)
            {
                mc.ConcussedUntil = now + TimeSpan.FromSeconds(_random.NextFloat(2.4f, 4.2f));
                mc.Morale = MathF.Max(0.15f, mc.Morale - 0.25f * intensity);
                if (TryComp<FirefightComponent>(mob, out var ff))
                    ff.Suppression = 1f;

                if (dist <= 4.6f && !mc.Static)
                    _standing.Down(mob, playSound: false, dropHeldItems: false);

                TrySayTactical(mob, mc, TacticalCommsKind.Shellshock, blastPos, now);
            }
        }
    }

    private void UpdateIlluminationFlares(TimeSpan now)
    {
        if (_theaterMap == MapId.Nullspace || !_northCommanderSystemActive && !_northCommanderSpawned)
            return;

        if (now < _nextIllumFlareAt)
            return;

        _nextIllumFlareAt = now + TimeSpan.FromSeconds(_random.NextFloat(36f, 48f));

        // Find an active contested firefight spot and illuminate the dark street!
        foreach (var sq in _squads.Values)
        {
            if (sq.Map != _theaterMap || sq.ThreatPos is not { } threat || sq.Leader is not { } ldr || !Exists(ldr))
                continue;

            if ((now - sq.LastCombat).TotalSeconds > 5.0 || IsInsideSouthBase(threat))
                continue;

            var mid = Vector2.Lerp(sq.Anchor, threat, 0.55f);
            var flare = Spawn("Flare", new MapCoordinates(mid, _theaterMap));
            if (TryComp<ExpendableLightComponent>(flare, out var light))
                _expendable.TryActivate((flare, light));

            _audio.PlayPvs(FlareGunSound, ldr, AudioParams.Default.WithVolume(-4f));
            if (TryComp<MarineComponent>(ldr, out var lc))
                TrySayTactical(ldr, lc, TacticalCommsKind.IllumFlare, mid, now);
            return;
        }
    }

    private void UpdateAmbientWarAudio(TimeSpan now)
    {
        if (_theaterMap == MapId.Nullspace || _northCommanderDefeated || (!_northCommanderSystemActive && !_northCommanderSpawned))
            return;

        if (now < _nextAmbientWarSoundAt)
            return;

        _nextAmbientWarSoundAt = now + TimeSpan.FromSeconds(_random.NextFloat(20f, 34f));

        // Play subtle muffled distant artillery/MG ambience on the outer ear edge of frontline players!
        var players = EntityQueryEnumerator<ActorComponent, MobStateComponent, TransformComponent>();
        while (players.MoveNext(out var pUid, out _, out var pState, out var px))
        {
            if (pState.CurrentState != MobState.Alive || px.MapID != _theaterMap)
                continue;

            var pPos = _transform.GetWorldPosition(px);
            if (IsInsideSouthBase(pPos))
                continue;

            var offset = _random.NextAngle().ToVec() * _random.NextFloat(16f, 22f);
            var soundCoords = px.Coordinates.Offset(offset);
            var spec = _random.Pick(DistantWarSounds);
            _audio.PlayPvs(spec, soundCoords, AudioParams.Default.WithVolume(-17f).WithMaxDistance(36f));
            return;
        }
    }

    // =========================================================================
    // LIVE PLAYER VOICE & RADIO COMMAND SYSTEM (SOUTH MARINES)
    // =========================================================================

    private void OnEntitySpoke(EntitySpokeEvent ev)
    {
        var speaker = ev.Source;
        if (!Exists(speaker) || !HasComp<ActorComponent>(speaker) || !_mobState.IsAlive(speaker))
            return;

        if (!_reaction.IsSouthPlayer(speaker))
            return;

        var cmd = ClassifyPlayerCommand(ev.Message);
        if (cmd == PlayerCommandKind.None)
            return;

        var now = _timing.CurTime;
        var xform = Transform(speaker);
        var pos = _transform.GetWorldPosition(xform);
        var map = xform.MapID;
        var lookDir = _transform.GetWorldRotation(xform).ToWorldVec();
        var isRadio = ev.Channel != null;
        var isCommander = IsPlayerCommanderOrOfficer(speaker);

        // Determine command reach and max units based on rank & radio
        var range = cmd == PlayerCommandKind.Medic
            ? 36f
            : isCommander
                ? (isRadio ? 52f : 32f)
                : (isRadio ? 22f : 15f);

        var maxUnits = cmd == PlayerCommandKind.Medic
            ? 1
            : isCommander ? 10 : 3;

        var orderTargetPos = pos + lookDir * 12f;

        // If player is issuing Smoke / Grenade / Suppress / Attack, lock onto nearest known enemy in look cone if available
        if (cmd is PlayerCommandKind.Smoke or PlayerCommandKind.Grenade or PlayerCommandKind.Suppress or PlayerCommandKind.Attack)
        {
            var bestEnemyScore = float.MaxValue;
            foreach (var contact in GetTeamContacts("south", map, now, 10f))
            {
                var toC = contact.Position - pos;
                var d = toC.Length();
                if (d < 2f || d > 28f)
                    continue;

                var dot = Vector2.Dot(lookDir, toC / d);
                if (dot < 0.35f)
                    continue;

                var sc = d - dot * 6f;
                if (sc < bestEnemyScore)
                {
                    bestEnemyScore = sc;
                    orderTargetPos = contact.Position;
                }
            }
        }

        // Gather eligible nearby South AI marines sorted by distance (or Medic role first for Medic call!)
        var candidates = new List<(EntityUid Uid, MarineComponent Comp, float Score)>();
        var coords = new MapCoordinates(pos, map);
        foreach (var (uid, comp) in _lookup.GetEntitiesInRange<MarineComponent>(coords, range, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (uid == speaker || HasComp<ActorComponent>(uid) || comp.Passive || comp.Static || comp.Team != "south" || !_mobState.IsAlive(uid))
                continue;

            var d = (_transform.GetWorldPosition(uid) - pos).Length();
            var score = d;
            if (cmd == PlayerCommandKind.Medic)
            {
                if (comp.MedsLeft <= 0)
                    continue;
                score -= comp.TacticalRole == MarineRole.Medic ? 25f : 0f;
            }
            else if (cmd == PlayerCommandKind.Smoke && comp.SmokesLeft > 0)
            {
                score -= 15f;
            }
            else if (cmd == PlayerCommandKind.Grenade && (comp.FragsLeft > 0 || comp.FlashesLeft > 0))
            {
                score -= 15f;
            }

            candidates.Add((uid, comp, score));
        }

        if (candidates.Count == 0)
            return;

        candidates.Sort((a, b) => a.Score.CompareTo(b.Score));

        var assigned = 0;
        var touchedSquads = new HashSet<int>();
        EntityUid? responder = null;

        for (var i = 0; i < candidates.Count && assigned < maxUnits; i++)
        {
            var (uid, comp, _) = candidates[i];
            responder ??= uid;
            assigned++;

            if (cmd == PlayerCommandKind.Release)
            {
                comp.PlayerOrderIssuer = null;
                comp.DirectPlayerOrder = PlayerCommandKind.None;
                comp.DirectOrderUntil = TimeSpan.Zero;
                if (comp.SquadId > 0 && _squads.TryGetValue(comp.SquadId, out var sq) && sq.PlayerCommander == speaker)
                {
                    sq.PlayerCommander = null;
                    sq.PlayerOrder = PlayerCommandKind.None;
                    sq.PlayerOrderUntil = TimeSpan.Zero;
                }

                continue;
            }

            if (cmd == PlayerCommandKind.Medic)
            {
                comp.PlayerOrderIssuer = speaker;
                comp.DirectPlayerOrder = PlayerCommandKind.Medic;
                comp.DirectOrderPos = pos;
                comp.DirectOrderUntil = now + TimeSpan.FromSeconds(25);
                comp.RescueTarget = speaker;
                comp.RescueHealUntil = TimeSpan.Zero;
                comp.NextRescueScan = now + TimeSpan.FromSeconds(10);
                break;
            }

            var duration = cmd switch
            {
                PlayerCommandKind.Smoke or PlayerCommandKind.Grenade => 8f,
                PlayerCommandKind.Suppress => 12f,
                PlayerCommandKind.Attack => 25f,
                _ => 40f,
            };

            comp.PlayerOrderIssuer = speaker;
            comp.DirectPlayerOrder = cmd;
            comp.DirectOrderPos = orderTargetPos;
            comp.DirectOrderDir = lookDir;
            comp.DirectOrderUntil = now + TimeSpan.FromSeconds(duration);

            if (comp.SquadId > 0 && touchedSquads.Add(comp.SquadId) && _squads.TryGetValue(comp.SquadId, out var squad))
            {
                if (cmd is PlayerCommandKind.Follow or PlayerCommandKind.Attack or PlayerCommandKind.Hold or PlayerCommandKind.Suppress)
                {
                    squad.PlayerCommander = speaker;
                    squad.PlayerOrder = cmd;
                    squad.PlayerOrderPos = orderTargetPos;
                    squad.PlayerOrderDir = lookDir;
                    squad.PlayerOrderUntil = now + TimeSpan.FromSeconds(duration);
                    squad.NextOrderEval = now;
                }
            }
        }

        if (responder is { } ackUid && TryComp<MarineComponent>(ackUid, out var ackComp))
        {
            var ackKind = cmd switch
            {
                PlayerCommandKind.Follow => TacticalCommsKind.PlayerAckFollow,
                PlayerCommandKind.Attack => TacticalCommsKind.PlayerAckAttack,
                PlayerCommandKind.Hold => TacticalCommsKind.PlayerAckHold,
                PlayerCommandKind.Smoke => TacticalCommsKind.PlayerAckSmoke,
                PlayerCommandKind.Grenade => TacticalCommsKind.PlayerAckGrenade,
                PlayerCommandKind.Suppress => TacticalCommsKind.PlayerAckSuppress,
                PlayerCommandKind.Medic => TacticalCommsKind.PlayerAckMedic,
                PlayerCommandKind.Release => TacticalCommsKind.PlayerAckRelease,
                _ => TacticalCommsKind.PlayerAckFollow,
            };

            TrySayTactical(ackUid, ackComp, ackKind, orderTargetPos, now, urgent: true);
        }
    }

    private bool IsPlayerCommanderOrOfficer(EntityUid player)
    {
        if (!_idCards.TryFindIdCard(player, out var card))
            return false;

        var id = MetaData(card.Owner).EntityPrototype?.ID ?? string.Empty;
        return id.Contains("Commander", StringComparison.OrdinalIgnoreCase)
               || id.Contains("Officer", StringComparison.OrdinalIgnoreCase);
    }

    private static PlayerCommandKind ClassifyPlayerCommand(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 120)
            return PlayerCommandKind.None;

        var msg = raw.ToLowerInvariant();

        if (msg.Contains("медик") || msg.Contains("ранен") || msg.Contains("лечи") || msg.Contains("перевяж") || msg.Contains("триста") || msg.Contains("medic"))
            return PlayerCommandKind.Medic;

        if (msg.Contains("отбой") || msg.Contains("вольно") || msg.Contains("к флагу") || msg.Contains("release"))
            return PlayerCommandKind.Release;

        if (msg.Contains("дым") || msg.Contains("smoke"))
            return PlayerCommandKind.Smoke;

        if (msg.Contains("гранат") || msg.Contains("флеш") || msg.Contains("осколоч") || msg.Contains("grenade") || msg.Contains("frag"))
            return PlayerCommandKind.Grenade;

        if (msg.Contains("подавлен") || msg.Contains("прижать") || msg.Contains("прижми") || msg.Contains("прикрой") || msg.Contains("suppress"))
            return PlayerCommandKind.Suppress;

        if (msg.Contains("за мной") || msg.Contains("ко мне") || msg.Contains("со мной") || msg.Contains("следуй") || msg.Contains("follow"))
            return PlayerCommandKind.Follow;

        if (msg.Contains("штурм") || msg.Contains("в атаку") || msg.Contains("вперёд") || msg.Contains("вперед") || msg.Contains("давим") || msg.Contains("атаку") || msg.Contains("attack") || msg.Contains("push"))
            return PlayerCommandKind.Attack;

        if (msg.Contains("стой") || msg.Contains("стоять") || msg.Contains("держим") || msg.Contains("оборон") || msg.Contains("позици") || msg.Contains("стоп") || msg.Contains("hold"))
            return PlayerCommandKind.Hold;

        return PlayerCommandKind.None;
    }

    // =========================================================================
    // DUAL-SIDE REAL WAR ARTILLERY / MORTAR SALVOS & C4 BREACHING CHARGES
    // =========================================================================

    public bool TryPlantBreachCharge(
        EntityUid planter,
        MarineComponent comp,
        EntityUid obstacle,
        Vector2 obstaclePos,
        MapId map,
        TimeSpan now)
    {
        if (!Exists(obstacle) || _breachCharges.Count >= 4)
            return false;

        // Avoid double-planting C4 on the same container/barricade or right next to an active charge
        for (var i = 0; i < _breachCharges.Count; i++)
        {
            var existing = _breachCharges[i];
            if (existing.TargetObstacle == obstacle
                || (existing.Map == map && (existing.Position - obstaclePos).LengthSquared() < 6.5f * 6.5f))
            {
                return false;
            }
        }

        // Spawn visible C4 on the blocking obstacle
        EntityUid chargeUid;
        if (_maps.TryFindGridAt(map, obstaclePos, out var gridUid, out var grid))
            chargeUid = Spawn("C4", new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, obstaclePos)));
        else
            chargeUid = Spawn("C4", new MapCoordinates(obstaclePos, map));

        var charge = new ActiveBreachCharge
        {
            ChargeUid = chargeUid,
            TargetObstacle = obstacle,
            Planter = planter,
            Map = map,
            Position = obstaclePos,
            DetonateAt = now + TimeSpan.FromSeconds(3.1),
            NextBeepAt = now,
        };
        _breachCharges.Add(charge);

        // Immediately add a live hazard so the planter and ALL nearby allies/players run back 8m!
        _hazards.Add(new TacticalHazard
        {
            Source = chargeUid,
            Map = map,
            Position = obstaclePos,
            Velocity = Vector2.Zero,
            Radius = 7.5f,
            Kind = TacticalHazardKind.Grenade,
            DetectedAt = now,
        });

        _audio.PlayPvs(BreachBeepSound, chargeUid, AudioParams.Default.WithVolume(0f));
        TrySayTactical(planter, comp, TacticalCommsKind.BreachPlant, obstaclePos, now, urgent: true);

        // Mark C4 breach point on the South Tactical Map in purple!
        if (comp.Team == "south")
            _marineMap.DrawAiCross(map, obstaclePos, 2.2f, color: 2, size: 1.8f);

        return true;
    }

    private void UpdateBreachCharges(TimeSpan now)
    {
        for (var i = _breachCharges.Count - 1; i >= 0; i--)
        {
            var charge = _breachCharges[i];

            if (now >= charge.NextBeepAt && now < charge.DetonateAt)
            {
                charge.NextBeepAt = now + TimeSpan.FromSeconds(0.8);
                if (Exists(charge.ChargeUid))
                    _audio.PlayPvs(BreachBeepSound, charge.ChargeUid, AudioParams.Default.WithVolume(0f));
            }

            if (now < charge.DetonateAt)
                continue;

            if (Exists(charge.ChargeUid))
                QueueDel(charge.ChargeUid);

            var impactCoords = new MapCoordinates(charge.Position, charge.Map);
            _explosion.QueueExplosion(
                impactCoords,
                "DemolitionCharge",
                totalIntensity: 48f,
                slope: 3.5f,
                maxTileIntensity: 22f,
                cause: charge.Planter is { } p && Exists(p) ? p : null,
                tileBreakScale: 0.12f,
                maxTileBreak: 1,
                canCreateVacuum: false);

            // Guarantee heavy blocking containers (500 HP ShippingContainer) / barricades shatter cleanly in 1 blast!
            if (Exists(charge.TargetObstacle) && TryComp<DamageableComponent>(charge.TargetObstacle, out var dmg))
            {
                var breachDmg = new DamageSpecifier();
                breachDmg.DamageDict["Structural"] = FixedPoint2.New(650f);
                _damageable.TryChangeDamage((charge.TargetObstacle, dmg), breachDmg, ignoreResistances: true, interruptsDoAfters: false);
            }

            TriggerBlastShockwave(charge.Position, charge.Map, maxRadius: 15f, kickStrength: 0.40f, now);

            RecordAcoustic(charge.Position, charge.Map, "explosion", loudness: 48f, isExplosion: true, now);

            // Wake up waiting soldiers nearby so they immediately surge through the freshly blown breach!
            foreach (var (_, mComp) in _lookup.GetEntitiesInRange<MarineComponent>(impactCoords, 16f, LookupFlags.Dynamic | LookupFlags.Uncontained))
            {
                if (!mComp.Passive)
                {
                    mComp.NextPathRequest = now;
                    mComp.BlockedByObstacle = null;
                    mComp.StuckCount = 0;
                }
            }

            _breachCharges.RemoveAt(i);
        }
    }

    public bool TryCallArtillerySalvo(
        string team,
        EntityUid caller,
        MarineComponent comp,
        Vector2 targetPos,
        MapId map,
        TimeSpan now,
        bool isWarCommander = false)
    {
        var isNorth = team == "north";
        var globalReadyAt = isNorth ? _nextNorthMortarGlobal : _nextSouthMortarGlobal;
        if (now < globalReadyAt || now < comp.NextOfficerMortarAt)
            return false;

        // Max 1 active salvo per team simultaneously (2 across the whole theater -> real war, smooth 30 TPS!)
        for (var i = 0; i < _mortars.Count; i++)
        {
            if (_mortars[i].Team == team)
                return false;
        }

        var callerPos = _transform.GetWorldPosition(caller);
        var dist = (targetPos - callerPos).Length();
        var maxRange = isWarCommander ? 130f : 48f;
        if (dist < 10f || dist > maxRange)
            return false;

        // Never shell inside South main base staging area (grid-local check works at any random map offset/rotation!)
        if (isNorth && IsInsideSouthBase(targetPos))
            return false;

        // Strict friendly-fire safety check: never shell allies, friendly players, or civilians!
        var safetyRadius = isNorth ? 8.5f : 9.5f;
        var coords = new MapCoordinates(targetPos, map);
        foreach (var (mob, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, safetyRadius, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (_mobState.IsDead(mob))
                continue;

            if (isNorth)
            {
                if (HasComp<Content.Server._Nestation.NorthKoreanGuard.NorthKoreanGuardComponent>(mob))
                    return false;
                if (TryComp<MarineComponent>(mob, out var mc) && (mc.Team == "north" || mc.Passive))
                    return false;
            }
            else
            {
                if (HasComp<ActorComponent>(mob) && _reaction.IsSouthPlayer(mob))
                    return false;
                if (TryComp<MarineComponent>(mob, out var mc) && (mc.Team == "south" || mc.Passive))
                    return false;
            }
        }

        // Balanced war tempo: impactful occasional mortar barrages instead of relentless artillery spam!
        var cooldown = isNorth
            ? (isWarCommander ? _random.NextFloat(68f, 92f) : (now < _northCmdPenaltyUntil ? 115f : _random.NextFloat(80f, 108f)))
            : _random.NextFloat(74f, 102f);

        if (isNorth)
            _nextNorthMortarGlobal = now + TimeSpan.FromSeconds(cooldown);
        else
            _nextSouthMortarGlobal = now + TimeSpan.FromSeconds(cooldown);

        comp.NextOfficerMortarAt = now + TimeSpan.FromSeconds(cooldown + 10f);

        // Spawn a visible lit flare as a fair, tense 3.2-second warning for players!
        var flareUid = Spawn("Flare", new MapCoordinates(targetPos, map));
        if (TryComp<ExpendableLightComponent>(flareUid, out var light))
            _expendable.TryActivate((flareUid, light));

        _mortars.Add(new ActiveMortarSalvo
        {
            Team = team,
            Map = map,
            Center = targetPos,
            Caller = caller,
            FlareUid = flareUid,
            StartedAt = now,
            NextShellAt = now + TimeSpan.FromSeconds(3.2),
            ShellsRemaining = _random.Next(2, 5),
            WhistlePlayed = false,
        });

        _audio.PlayPvs(MortarLaunchSound, caller, AudioParams.Default.WithVolume(-1f));
        TrySayTactical(
            caller,
            comp,
            isNorth ? TacticalCommsKind.OfficerMortar : TacticalCommsKind.CommanderMortarSouth,
            targetPos,
            now,
            urgent: true);

        // Draw live red Artillery Danger Circle + X on the Tactical Map so players see incoming fire!
        _marineMap.DrawAiCircle(map, targetPos, 5.5f, color: 1, size: 1.5f);
        _marineMap.DrawAiCross(map, targetPos, 3.0f, color: 1, size: 1.8f);

        return true;
    }

    public bool TryCallSystemNorthMortarSalvo(Vector2 targetPos, MapId map, TimeSpan now)
    {
        if (_northCommanderDefeated || now < _nextNorthMortarGlobal || IsInsideSouthBase(targetPos))
            return false;

        for (var i = 0; i < _mortars.Count; i++)
        {
            if (_mortars[i].Team == "north")
                return false;
        }

        // Strict friendly-fire safety check: never shell North troops or civilians!
        var coords = new MapCoordinates(targetPos, map);
        foreach (var (mob, _) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, 8.5f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (_mobState.IsDead(mob))
                continue;

            if (HasComp<Content.Server._Nestation.NorthKoreanGuard.NorthKoreanGuardComponent>(mob))
                return false;
            if (TryComp<MarineComponent>(mob, out var mc) && (mc.Team == "north" || mc.Passive))
                return false;
        }

        var cooldown = _random.NextFloat(70f, 96f);
        _nextNorthMortarGlobal = now + TimeSpan.FromSeconds(cooldown);

        var flareUid = Spawn("Flare", new MapCoordinates(targetPos, map));
        if (TryComp<ExpendableLightComponent>(flareUid, out var light))
            _expendable.TryActivate((flareUid, light));

        _mortars.Add(new ActiveMortarSalvo
        {
            Team = "north",
            Map = map,
            Center = targetPos,
            Caller = null,
            FlareUid = flareUid,
            StartedAt = now,
            NextShellAt = now + TimeSpan.FromSeconds(3.2),
            ShellsRemaining = _random.Next(2, 5),
            WhistlePlayed = false,
        });

        _audio.PlayPvs(MortarLaunchSound, flareUid, AudioParams.Default.WithVolume(-1f));
        _marineMap.DrawAiCircle(map, targetPos, 5.5f, color: 1, size: 1.5f);
        _marineMap.DrawAiCross(map, targetPos, 3.0f, color: 1, size: 1.8f);
        return true;
    }

    public bool TryCallNorthMortarStrike(EntityUid officer, MarineComponent comp, Vector2 targetPos, MapId map, TimeSpan now)
    {
        if (_northCommanderDefeated || comp.Team != "north" || comp.TacticalRole != MarineRole.Officer)
            return false;

        var enemiesClustered = CountEnemiesNear("north", targetPos, map, 8.5f, now, 8f);
        if (enemiesClustered < 3)
            return false;

        return TryCallArtillerySalvo("north", officer, comp, targetPos, map, now, comp.IsWarCommander);
    }

    private void UpdateMortarSalvos(TimeSpan now)
    {
        for (var i = _mortars.Count - 1; i >= 0; i--)
        {
            var salvo = _mortars[i];

            // Play incoming mortar shell whistle 1.2s before each impact so players hear it coming!
            if (!salvo.WhistlePlayed && (salvo.NextShellAt - now).TotalSeconds <= 1.2)
            {
                salvo.WhistlePlayed = true;
                if (salvo.FlareUid is { } f && Exists(f))
                    _audio.PlayPvs(MortarWhistleSound, f, AudioParams.Default.WithVolume(2f));
            }

            if (now < salvo.NextShellAt)
                continue;

            var scatter = new Vector2(_random.NextFloat(-3.4f, 3.4f), _random.NextFloat(-3.4f, 3.4f));
            var impactPos = salvo.Center + scatter;
            var impactCoords = new MapCoordinates(impactPos, salvo.Map);

            // Real war mortar burst — lethal in open street, survivable by diving inside buildings/behind walls!
            _explosion.QueueExplosion(
                impactCoords,
                "Default",
                totalIntensity: 20f,
                slope: 4.5f,
                maxTileIntensity: 3.8f,
                cause: salvo.Caller is { } c && Exists(c) ? c : null,
                tileBreakScale: 0.35f,
                maxTileBreak: 2,
                canCreateVacuum: false);

            RecordAcoustic(impactPos, salvo.Map, "explosion", loudness: 46f, isExplosion: true, now);
            TriggerBlastShockwave(impactPos, salvo.Map, maxRadius: 18f, kickStrength: 0.46f, now);

            salvo.ShellsRemaining--;
            if (salvo.ShellsRemaining <= 0)
            {
                if (salvo.FlareUid is { } flare && Exists(flare))
                    QueueDel(flare);

                _mortars.RemoveAt(i);
            }
            else
            {
                salvo.NextShellAt = now + TimeSpan.FromSeconds(_random.NextFloat(0.85f, 1.30f));
                salvo.WhistlePlayed = false;
            }
        }
    }

    // =========================================================================
    // PHYSICAL WAR COMMANDERS (NORTH GENERAL + AI SOUTH COMMANDER FALLBACK!)
    // =========================================================================

    public bool HasAliveHumanSouthOfficer()
    {
        var query = EntityQueryEnumerator<ActorComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out _, out var state))
        {
            if (state.CurrentState == MobState.Alive && IsPlayerCommanderOrOfficer(uid))
                return true;
        }

        return false;
    }

    public void EnsureWarCommanders(MapId map, Vector2 southHqPos, Vector2 northHqPos, TimeSpan now)
    {
        _theaterMap = map;
        _northBasePos = northHqPos;

        // 1. North War Commander operates SYSTEMICALLY from underground DPRK Command HQ
        //    until ALL flags are captured — then physically steps out at DPRK Base as Final Boss!
        if (!_northCommanderSpawned && !_northCommanderDefeated)
            _northCommanderSystemActive = true;

        // 2. South AI War Commander (spawns automatically ONLY if NO human player is Officer/Commander!)
        var hasHumanOfficer = HasAliveHumanSouthOfficer();
        _southAiCommanding = !hasHumanOfficer;

        if (_southAiCommanding && !_southCommanderSpawned && (_southCommander == null || !Exists(_southCommander.Value)))
        {
            _southCommanderSpawned = true;
            if (TrySpawnUnitNear(map, southHqPos, "MobMarineCommander", out var southCmd))
            {
                _southCommander = southCmd;
                if (TryComp<MarineComponent>(southCmd, out var sComp))
                {
                    sComp.IsWarCommander = true;
                    sComp.Alertness = 1f;
                }

                // Spawn 2 Marine bodyguards/escorts for the South Commander!
                for (var i = 0; i < 2; i++)
                {
                    if (TrySpawnUnitNear(map, southHqPos + new Vector2(i == 0 ? -2f : 2f, -1.5f), "MobMarine", out var bg)
                        && TryComp<MarineComponent>(bg, out var bgComp))
                    {
                        bgComp.BodyguardOf = southCmd;
                        bgComp.Alertness = 1f;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Called ONLY when ALL flags on the map have been captured by South Korea!
    /// Deploys the physical DPRK War Commander + 4 Elite Guard bodyguards at the DPRK HQ Base for the final showdown.
    /// </summary>
    public void DeployNorthBossCommander(MapId map, Vector2 hqPos, TimeSpan now)
    {
        if (_northCommanderSpawned || _northCommanderDefeated)
            return;

        _theaterMap = map;
        _northBasePos = hqPos;
        _northCommanderSpawned = true;
        _northCommanderSystemActive = false;

        if (TrySpawnUnitNear(map, hqPos, "MobNorthKoreanCommander", out var northCmd))
        {
            _northCommander = northCmd;
            if (TryComp<MarineComponent>(northCmd, out var nComp))
            {
                nComp.IsWarCommander = true;
                nComp.Alertness = 1f;
            }

            // Spawn 4 Elite Guard bodyguards to defend the DPRK General to the death!
            var offsets = new[]
            {
                new Vector2(-2.2f, 1.8f),
                new Vector2(2.2f, 1.8f),
                new Vector2(-2.2f, -1.8f),
                new Vector2(2.2f, -1.8f),
            };
            for (var i = 0; i < offsets.Length; i++)
            {
                if (TrySpawnUnitNear(map, hqPos + offsets[i], "MobNorthKoreanElite", out var bg)
                    && TryComp<MarineComponent>(bg, out var bgComp))
                {
                    bgComp.BodyguardOf = northCmd;
                    bgComp.Alertness = 1f;
                }
            }

            // Mark the General's Last Stand on the Tactical Map!
            _marineMap.DrawAiCircle(map, hqPos, 6.0f, color: 1, size: 1.8f);
            _marineMap.DrawAiCross(map, hqPos, 4.0f, color: 1, size: 2.0f);

            _chatManager.DispatchServerAnnouncement("ШТАБ: ВСЕ РУБЕЖИ ЗАХВАЧЕНЫ! Генерал КНА вышел из бункера на базе северян с отрядом гвардии — ЛИКВИДИРУЙТЕ КОМАНДУЮЩЕГО КНА!");
        }
    }

    private bool TrySpawnUnitNear(MapId map, Vector2 origin, string proto, out EntityUid spawned)
    {
        spawned = default;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var offset = attempt == 0
                ? Vector2.Zero
                : new Vector2(_random.NextFloat(-3.5f, 3.5f), _random.NextFloat(-3.5f, 3.5f));
            var pos = origin + offset;
            if (!_maps.TryFindGridAt(map, pos, out var gridUid, out var grid))
                continue;

            var coords = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, pos));
            spawned = Spawn(proto, coords);
            return true;
        }

        return false;
    }

    private void UpdateWarCommanders(TimeSpan now)
    {
        // Re-check if a human Officer joined mid-round! If so, AI South Commander yields theater control to human player.
        var hasHumanOfficer = HasAliveHumanSouthOfficer();
        _southAiCommanding = !hasHumanOfficer;

        // 1. Validate / handle physical North War Commander Boss death (only active after ALL flags captured!)
        if (_northCommander is { } nCmd)
        {
            if (!Exists(nCmd) || !_mobState.IsAlive(nCmd))
            {
                _northCommander = null;
                _northCommanderDefeated = true;
                _northCommanderSystemActive = false;
                _northCmdPenaltyUntil = now + TimeSpan.FromMinutes(30);
                _chatManager.DispatchServerAnnouncement("ШТАБ: ГЕНЕРАЛ КНА ЛИКВИДИРОВАН! Штаб и артиллерия северян полностью разгромлены — Хаджин наш!");
            }
        }

        // 2. Validate South AI Commander (only if no human Officer!)
        if (_southCommander is { } sCmd && (!Exists(sCmd) || !_mobState.IsAlive(sCmd)))
        {
            _southCommander = null;
            if (_southAiCommanding)
            {
                // Promote surviving South squad leader to keep offensive cohesive
                var q = EntityQueryEnumerator<MarineComponent>();
                while (q.MoveNext(out var uid, out var mc))
                {
                    if (mc.Team == "south" && !mc.Passive && !mc.Static && !HasComp<ActorComponent>(uid) && _mobState.IsAlive(uid))
                    {
                        mc.IsWarCommander = true;
                        _southCommander = uid;
                        break;
                    }
                }
            }
        }

        // 3. NORTH WAR COMMANDER THEATER ORCHESTRATION (Systemic HQ Mode until last flag -> Physical Boss Mode after!)
        if (!_northCommanderDefeated)
        {
            if (_northCommander is { } activeNorth && Exists(activeNorth) && TryComp<MarineComponent>(activeNorth, out var northComp))
                RunNorthCommanderBrain(activeNorth, northComp, now);
            else if (_northCommanderSystemActive && _theaterMap != MapId.Nullspace)
                RunSystemNorthCommanderBrain(_theaterMap, now);
        }

        // 4. SOUTH AI WAR COMMANDER THEATER ORCHESTRATION (when no human Officer player!)
        if (_southAiCommanding && _southCommander is { } activeSouth && Exists(activeSouth) && TryComp<MarineComponent>(activeSouth, out var southComp))
            RunSouthCommanderBrain(activeSouth, southComp, now);

        // 5. LIVE AI TACTICAL MAP BRIEFING DRAWING (updates every ~18s when no human Officer is drawing!)
        if (_southAiCommanding && now >= _nextTacMapDraw)
        {
            _nextTacMapDraw = now + TimeSpan.FromSeconds(18);
            DrawSouthTacticalMapPlan(now);
        }
    }

    private void DrawSouthTacticalMapPlan(TimeSpan now)
    {
        // Locate all unraised flagpoles + South squads across all lanes!
        MapId map = MapId.Nullspace;
        var unraised = new List<(int Order, Vector2 Pos)>();

        var flags = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
        while (flags.MoveNext(out _, out var fl, out var fx))
        {
            if (fx.MapID == MapId.Nullspace)
                continue;

            map = fx.MapID;
            if (!fl.Raised)
                unraised.Add((fl.Order, _transform.GetWorldPosition(fx)));
        }

        if (map == MapId.Nullspace)
            return;

        unraised.Sort((a, b) => a.Order.CompareTo(b.Order));

        var southSquads = new List<MarineSquad>();
        var southSum = Vector2.Zero;
        foreach (var sq in _squads.Values)
        {
            if (sq.Team != "south" || sq.Map != map || sq.Members.Count == 0)
                continue;

            southSquads.Add(sq);
            southSum += sq.Anchor;
        }

        if (southSquads.Count == 0 && unraised.Count == 0)
            return;

        var refPos = unraised.Count > 0 ? unraised[0].Pos : (southSum / southSquads.Count);
        _marineMap.ClearAiStrokes(map, refPos);

        // 1. Circle top 2 active unraised flags in White (3)
        for (var i = 0; i < Math.Min(2, unraised.Count); i++)
            _marineMap.DrawAiCircle(map, unraised[i].Pos, 4.0f, color: 3, size: 1.4f);

        // 2. Per-Squad Multi-Lane Tactical Arrows (White = Center Assault, Purple = West/East/Rear Flankers!)
        var drawnArrows = 0;
        for (var i = 0; i < southSquads.Count && drawnArrows < 6; i++)
        {
            var sq = southSquads[i];
            if (sq.ObjectivePos == Vector2.Zero)
                continue;

            var len = (sq.ObjectivePos - sq.Anchor).Length();
            if (sq.SquadRole == MarineSquadRole.EngineerSupport)
            {
                _marineMap.DrawAiCircle(map, sq.Anchor, 2.8f, color: 3, size: 1.3f);
                drawnArrows++;
                continue;
            }

            if (len < 6.0f)
                continue;

            if (sq.SquadRole is MarineSquadRole.WestFlank or MarineSquadRole.EastFlank or MarineSquadRole.RearInfiltrate)
            {
                var side = sq.SquadRole == MarineSquadRole.WestFlank ? -1 : 1;
                _marineMap.DrawAiCurvedFlankArrow(map, sq.Anchor, sq.ObjectivePos, side, color: 2, size: 1.5f);
            }
            else
            {
                _marineMap.DrawAiArrow(map, sq.Anchor, sq.ObjectivePos, color: 3, size: 1.6f);
            }

            drawnArrows++;
        }

        // 3. Red (1) Spotted Enemy MG Nests / High-Threat Strongpoints (up to 3)!
        var marked = 0;
        foreach (var contact in GetTeamContacts("south", map, now, 16f))
        {
            if (!contact.IsEmplacement && !contact.IsElite && contact.ThreatScore < 14f)
                continue;

            _marineMap.DrawAiCross(map, contact.Position, 2.6f, color: 1, size: 1.7f);
            if (contact.IsEmplacement)
                _marineMap.DrawAiCircle(map, contact.Position, 3.6f, color: 1, size: 1.3f);

            marked++;
            if (marked >= 3)
                break;
        }
    }

    private void RunSystemNorthCommanderBrain(MapId map, TimeSpan now)
    {
        // Underground DPRK Command HQ: coordinates mortar strikes, dual-flank pincers & counter-attacks theater-wide!
        Vector2? hotCluster = null;
        var bestScore = 0f;

        foreach (var contact in GetTeamContacts("north", map, now, 12f))
        {
            if (IsInsideSouthBase(contact.Position))
                continue;

            var clusterCount = CountEnemiesNear("north", contact.Position, map, 9.0f, now, 10f);
            var score = clusterCount * 10f + (contact.IsPlayer ? 14f : 0f) + contact.ThreatScore * 0.45f;
            if (score > bestScore)
            {
                bestScore = score;
                hotCluster = contact.Position;
            }
        }

        // Priority override: any flag actively being raised right now!
        var flags = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
        while (flags.MoveNext(out _, out var fl, out var fx))
        {
            if (!fl.Raised && fl.Raiser != null && fx.MapID == map)
            {
                hotCluster = _transform.GetWorldPosition(fx);
                bestScore = 999f;
                break;
            }
        }

        if (hotCluster is not { } target)
            return;

        // A. Call Systemic DPRK Mortar Barrage ONLY on dense clusters (3+ targets) or active flag capture!
        var clusterSize = CountEnemiesNear("north", target, map, 9.0f, now, 10f);
        if (clusterSize >= 3 || bestScore >= 999f)
            TryCallSystemNorthMortarSalvo(target, map, now);

        // B. Coordinate at most 2 eligible North squads (prefer MobileReserve / nearby MainAssault; NEVER yank West/East/Rear flankers off distant lanes!)
        var nearNorthSquads = new List<(MarineSquad Squad, float Score, float Dist)>();
        foreach (var sq in _squads.Values)
        {
            if (sq.Team != "north" || sq.Map != map || sq.Members.Count < 2 || sq.Order == MarineSquadOrder.EscortCommander)
                continue;

            var d = (sq.Anchor - target).Length();
            var isSpecialistLane = sq.SquadRole is MarineSquadRole.WestFlank or MarineSquadRole.EastFlank or MarineSquadRole.RearInfiltrate or MarineSquadRole.EngineerSupport;
            var maxPull = sq.SquadRole == MarineSquadRole.MobileReserve
                ? 68f
                : isSpecialistLane ? 26f : 42f;
            if (d > maxPull)
                continue;

            var score = d - (sq.SquadRole == MarineSquadRole.MobileReserve ? 22f : 0f);
            nearNorthSquads.Add((sq, score, d));
        }

        nearNorthSquads.Sort((a, b) => a.Score.CompareTo(b.Score));
        if (nearNorthSquads.Count >= 1)
        {
            var sq1 = nearNorthSquads[0].Squad;
            sq1.ObjectivePos = target;
            sq1.ThreatPos = target;
            sq1.FlankSide = 1;
            sq1.Order = nearNorthSquads[0].Dist > 22f ? MarineSquadOrder.QrfCounterAttack : MarineSquadOrder.PincerAttack;

            if (nearNorthSquads.Count >= 2)
            {
                var sq2 = nearNorthSquads[1].Squad;
                sq2.ObjectivePos = target;
                sq2.ThreatPos = target;
                sq2.FlankSide = -1;
                sq2.Order = nearNorthSquads[1].Dist > 20f ? MarineSquadOrder.QrfCounterAttack : MarineSquadOrder.PincerAttack;
            }

            if (now >= _nextSystemNorthShout && sq1.Leader is { } relayLeader && TryComp<MarineComponent>(relayLeader, out var relayComp))
            {
                _nextSystemNorthShout = now + TimeSpan.FromSeconds(22f);
                _audio.PlayPvs(OfficerWhistleSound, relayLeader, AudioParams.Default.WithVolume(-1f));
                TrySayTactical(relayLeader, relayComp, TacticalCommsKind.CommanderOrderNorth, target, now);
            }
        }
    }

    private void RunNorthCommanderBrain(EntityUid commander, MarineComponent comp, TimeSpan now)
    {
        var xform = Transform(commander);
        var map = xform.MapID;

        // Find highest-value South concentration across the whole map for Artillery & Double-Envelopment Pincer!
        Vector2? hotCluster = null;
        var bestScore = 0f;

        foreach (var contact in GetTeamContacts("north", map, now, 12f))
        {
            var clusterCount = CountEnemiesNear("north", contact.Position, map, 8.5f, now, 10f);
            var score = clusterCount * 10f + (contact.IsPlayer ? 12f : 0f) + contact.ThreatScore * 0.4f;
            if (score > bestScore)
            {
                bestScore = score;
                hotCluster = contact.Position;
            }
        }

        // Also check if any flagpole is actively being raised right now!
        var flags = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
        while (flags.MoveNext(out _, out var fl, out var fx))
        {
            if (!fl.Raised && fl.Raiser != null && fx.MapID == map)
            {
                hotCluster = _transform.GetWorldPosition(fx);
                bestScore = 999f;
                break;
            }
        }

        if (hotCluster is not { } target)
            return;

        // A. Call Commander Mortar Barrage on dense South cluster (3+ targets) or flag raisers!
        var clusterSize = CountEnemiesNear("north", target, map, 8.5f, now, 10f);
        if (clusterSize >= 3 || bestScore >= 999f)
            TryCallArtillerySalvo("north", commander, comp, target, map, now, isWarCommander: true);

        // B. Synchronized Dual-Flank Pincer: coordinate at most 2 nearby North squads without dragging distant flankers!
        var nearNorthSquads = new List<(MarineSquad Squad, float Dist)>();
        foreach (var sq in _squads.Values)
        {
            if (sq.Team != "north" || sq.Map != map || sq.Members.Count < 2 || sq.Order == MarineSquadOrder.EscortCommander)
                continue;

            var d = (sq.Anchor - target).Length();
            var maxPull = sq.SquadRole == MarineSquadRole.MobileReserve ? 55f : 32f;
            if (d < maxPull)
                nearNorthSquads.Add((sq, d));
        }

        nearNorthSquads.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        if (nearNorthSquads.Count >= 2)
        {
            var sq1 = nearNorthSquads[0].Squad;
            var sq2 = nearNorthSquads[1].Squad;

            sq1.ObjectivePos = target;
            sq1.ThreatPos = target;
            sq1.FlankSide = 1;
            sq1.Order = MarineSquadOrder.PincerAttack;

            sq2.ObjectivePos = target;
            sq2.ThreatPos = target;
            sq2.FlankSide = -1;
            sq2.Order = nearNorthSquads[1].Dist > 22f ? MarineSquadOrder.QrfCounterAttack : MarineSquadOrder.PincerAttack;

            if (now >= comp.NextOfficerWhistleAt)
            {
                comp.NextOfficerWhistleAt = now + TimeSpan.FromSeconds(24f);
                _audio.PlayPvs(OfficerWhistleSound, commander, AudioParams.Default.WithVolume(0f));
                TrySayTactical(commander, comp, TacticalCommsKind.CommanderOrderNorth, target, now);
            }
        }
    }

    private void RunSouthCommanderBrain(EntityUid commander, MarineComponent comp, TimeSpan now)
    {
        var xform = Transform(commander);
        var map = xform.MapID;

        // Prioritize North MG nests & dense defender strongpoints blocking the South offensive!
        Vector2? priorityStrongpoint = null;
        var bestScore = 0f;

        foreach (var contact in GetTeamContacts("south", map, now, 12f))
        {
            var clusterCount = CountEnemiesNear("south", contact.Position, map, 8.5f, now, 10f);
            var score = clusterCount * 10f + (contact.IsEmplacement ? 18f : 0f) + (contact.IsElite ? 8f : 0f);
            if (score > bestScore)
            {
                bestScore = score;
                priorityStrongpoint = contact.Position;
            }
        }

        if (priorityStrongpoint is not { } target)
            return;

        // A. Call South Artillery / Mortar Support on North MG nests & strongpoints!
        if (bestScore >= 18f)
            TryCallArtillerySalvo("south", commander, comp, target, map, now, isWarCommander: true);

        // B. Coordinate dual-flank South Pincer against priority strongpoint ONLY among nearby non-specialist squads!
        var nearSouthSquads = new List<(MarineSquad Squad, float Dist)>();
        foreach (var sq in _squads.Values)
        {
            if (sq.Team != "south" || sq.Map != map || sq.Members.Count < 2
                || sq.PlayerCommander != null || sq.Order == MarineSquadOrder.EscortCommander
                || sq.SquadRole == MarineSquadRole.RearInfiltrate)
            {
                continue;
            }

            var d = (sq.Anchor - target).Length();
            var maxPull = sq.SquadRole is MarineSquadRole.WestFlank or MarineSquadRole.EastFlank ? 24f : 34f;
            if (d < maxPull)
                nearSouthSquads.Add((sq, d));
        }

        nearSouthSquads.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        if (nearSouthSquads.Count >= 2)
        {
            nearSouthSquads[0].Squad.FlankSide = 1;
            nearSouthSquads[0].Squad.Order = MarineSquadOrder.PincerAttack;
            nearSouthSquads[0].Squad.ThreatPos = target;

            nearSouthSquads[1].Squad.FlankSide = -1;
            nearSouthSquads[1].Squad.Order = MarineSquadOrder.PincerAttack;
            nearSouthSquads[1].Squad.ThreatPos = target;

            TrySayTactical(commander, comp, TacticalCommsKind.CommanderOrderSouth, target, now);
        }
    }

    // =========================================================================
    // ACOUSTIC EVENT BUS
    // =========================================================================

    public void RecordAcoustic(Vector2 pos, MapId map, string team, float loudness, bool isExplosion, TimeSpan now)
    {
        _acoustics[_acousticHead] = new AcousticEvent
        {
            Position = pos,
            Map = map,
            Team = team,
            Loudness = loudness,
            Time = now,
            IsExplosion = isExplosion,
        };

        _acousticHead = (_acousticHead + 1) % MaxAcousticEvents;
        if (_acousticCount < MaxAcousticEvents)
            _acousticCount++;
    }

    public bool TryGetNearestHostileSound(
        string selfTeam,
        Vector2 pos,
        MapId map,
        float maxRange,
        float maxAgeSeconds,
        TimeSpan now,
        out AcousticEvent bestEvent)
    {
        bestEvent = default;
        var found = false;
        var bestScore = float.MaxValue;

        for (var i = 0; i < _acousticCount; i++)
        {
            var ev = _acoustics[i];
            if (ev.Map != map)
                continue;

            var age = (float) (now - ev.Time).TotalSeconds;
            if (age < 0f || age > maxAgeSeconds)
                continue;

            if (!ev.IsExplosion && ev.Team == selfTeam)
                continue;

            var effectiveRange = MathF.Min(maxRange, ev.Loudness);
            var dist = (ev.Position - pos).Length();
            if (dist > effectiveRange)
                continue;

            var score = dist + age * 4f;
            if (score < bestScore)
            {
                bestScore = score;
                bestEvent = ev;
                found = true;
            }
        }

        return found;
    }

    public bool TryGetNearestAnyShot(
        Vector2 pos,
        MapId map,
        float maxRange,
        float maxAgeSeconds,
        TimeSpan now,
        out AcousticEvent bestEvent)
    {
        bestEvent = default;
        var found = false;
        var bestDist = float.MaxValue;

        for (var i = 0; i < _acousticCount; i++)
        {
            var ev = _acoustics[i];
            if (ev.Map != map)
                continue;

            var age = (float) (now - ev.Time).TotalSeconds;
            if (age < 0f || age > maxAgeSeconds)
                continue;

            var dist = (ev.Position - pos).Length();
            if (dist > maxRange || dist >= bestDist)
                continue;

            bestDist = dist;
            bestEvent = ev;
            found = true;
        }

        return found;
    }

    // =========================================================================
    // SHARED TEAM INTELLIGENCE BLACKBOARD
    // =========================================================================

    private Dictionary<EntityUid, TacticalContact> GetTeamIntel(string team)
    {
        if (!_intel.TryGetValue(team, out var dict))
        {
            dict = new Dictionary<EntityUid, TacticalContact>();
            _intel[team] = dict;
        }

        return dict;
    }

    public void ReportContact(
        string team,
        EntityUid spotter,
        EntityUid target,
        Vector2 targetPos,
        Vector2 targetVel,
        MapId map,
        float threatScore,
        TimeSpan now)
    {
        if (string.IsNullOrEmpty(team) || team == "civil" || !Exists(target))
            return;

        var dict = GetTeamIntel(team);
        var isPlayer = HasComp<ActorComponent>(target);
        var isEmplacement = TryComp<MarineComponent>(target, out var tm) && tm.Emplacement != null;
        var isElite = tm != null && (tm.TacticalRole == MarineRole.Elite || tm.TacticalRole == MarineRole.Officer);

        if (dict.TryGetValue(target, out var existing))
        {
            existing.Position = targetPos;
            existing.Velocity = Vector2.Lerp(existing.Velocity, targetVel, 0.5f);
            existing.LastSeen = now;
            existing.Map = map;
            existing.ThreatScore = MathF.Max(existing.ThreatScore * 0.85f, threatScore);
            existing.SpottedBy = spotter;
            existing.IsPlayer = isPlayer;
            existing.IsEmplacement = isEmplacement;
            existing.IsElite = isElite;
        }
        else
        {
            dict[target] = new TacticalContact
            {
                Target = target,
                Map = map,
                Position = targetPos,
                Velocity = targetVel,
                FirstSeen = now,
                LastSeen = now,
                ThreatScore = threatScore,
                IsPlayer = isPlayer,
                IsEmplacement = isEmplacement,
                IsElite = isElite,
                SpottedBy = spotter,
            };
        }

        // Realistic local radio relay (18m, approximate +-2.5m sector cue — NOT 34m telepathic wallhack!)
        var spotterPos = _transform.GetWorldPosition(spotter);
        var coords = new MapCoordinates(spotterPos, map);

        foreach (var (ally, allyComp) in _lookup.GetEntitiesInRange<MarineComponent>(coords, 18f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (ally == spotter || allyComp.Team != team || allyComp.Passive || HasComp<ActorComponent>(ally) || _mobState.IsDead(ally))
                continue;

            allyComp.Alertness = MathF.Min(1f, allyComp.Alertness + 0.35f);
            var approxPos = targetPos + new Vector2(_random.NextFloat(-2.5f, 2.5f), _random.NextFloat(-2.5f, 2.5f));

            if (allyComp.Target == null && (now - allyComp.MemSeen).TotalSeconds > 2.4)
            {
                allyComp.HeardPoint = approxPos;
                allyComp.HeardUntil = now + TimeSpan.FromSeconds(10);
            }
        }
    }

    public IEnumerable<TacticalContact> GetTeamContacts(string team, MapId map, TimeSpan now, float maxAgeSeconds = 12f)
    {
        if (!_intel.TryGetValue(team, out var dict))
            yield break;

        foreach (var contact in dict.Values)
        {
            if (contact.Map != map)
                continue;

            if ((now - contact.LastSeen).TotalSeconds > maxAgeSeconds)
                continue;

            if (!Exists(contact.Target) || (HasComp<MobStateComponent>(contact.Target) && _mobState.IsDead(contact.Target)))
                continue;

            yield return contact;
        }
    }

    public TacticalContact? GetNearestContact(string team, Vector2 pos, MapId map, float maxRange, float maxAgeSeconds, TimeSpan now)
    {
        if (!_intel.TryGetValue(team, out var dict))
            return null;

        TacticalContact? best = null;
        var bestScore = float.MaxValue;

        foreach (var contact in dict.Values)
        {
            if (contact.Map != map)
                continue;

            var age = (float) (now - contact.LastSeen).TotalSeconds;
            if (age > maxAgeSeconds)
                continue;

            if (!Exists(contact.Target) || (HasComp<MobStateComponent>(contact.Target) && _mobState.IsDead(contact.Target)))
                continue;

            var dist = (contact.Position - pos).Length();
            if (dist > maxRange)
                continue;

            var score = dist - contact.ThreatScore * 0.3f + age * 1.1f;
            if (score < bestScore)
            {
                bestScore = score;
                best = contact;
            }
        }

        return best;
    }

    public int CountEnemiesNear(string selfTeam, Vector2 pos, MapId map, float radius, TimeSpan now, float maxAge = 10f)
    {
        if (!_intel.TryGetValue(selfTeam, out var dict))
            return 0;

        var count = 0;
        var r2 = radius * radius;
        foreach (var contact in dict.Values)
        {
            if (contact.Map != map || (now - contact.LastSeen).TotalSeconds > maxAge)
                continue;

            if (!Exists(contact.Target) || (HasComp<MobStateComponent>(contact.Target) && _mobState.IsDead(contact.Target)))
                continue;

            if ((contact.Position - pos).LengthSquared() <= r2)
                count++;
        }

        return count;
    }

    // =========================================================================
    // COVER RESERVATION SYSTEM
    // =========================================================================

    public void ReserveCover(EntityUid owner, MapId map, Vector2 pos, TimeSpan until)
    {
        _coverReservations[owner] = (map, pos, until);
    }

    public void ReleaseCover(EntityUid owner)
    {
        _coverReservations.Remove(owner);
    }

    public bool IsCoverReservedByOther(EntityUid self, MapId map, Vector2 candidate, TimeSpan now)
    {
        var r2 = CoverReserveRadius * CoverReserveRadius;
        foreach (var (owner, res) in _coverReservations)
        {
            if (owner == self || res.Map != map || now >= res.Until)
                continue;

            if ((res.Pos - candidate).LengthSquared() <= r2)
                return true;
        }

        return false;
    }

    // =========================================================================
    // BATTLEFIELD HAZARDS & REACTOR STATE
    // =========================================================================

    private void ScanHazardsAndReactor(TimeSpan now)
    {
        _hazards.Clear();
        _smokeCache.Clear();

        // 0. Cache active smoke cloud positions once per 0.25s (eliminates thousands of spatial lookups!)
        var smokes = EntityQueryEnumerator<SmokeComponent, TransformComponent>();
        while (smokes.MoveNext(out _, out _, out var sx))
        {
            if (sx.MapID != MapId.Nullspace)
                _smokeCache.Add((_transform.GetWorldPosition(sx), sx.MapID));
        }

        // 1. Live armed grenades & timed explosives (exclude non-lethal smoke grenades)
        var timers = EntityQueryEnumerator<ActiveTimerTriggerComponent, TransformComponent>();
        while (timers.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            if (HasComp<SmokeOnTriggerComponent>(uid) && !HasComp<ExplosiveComponent>(uid) && !HasComp<ExplodeOnTriggerComponent>(uid))
                continue;

            var pos = _transform.GetWorldPosition(xform);
            var vel = TryComp<PhysicsComponent>(uid, out var body) ? body.LinearVelocity : Vector2.Zero;
            var radius = HasComp<ExplosiveComponent>(uid) ? 7.5f : 6.2f;

            _hazards.Add(new TacticalHazard
            {
                Source = uid,
                Map = xform.MapID,
                Position = pos,
                Velocity = vel,
                Radius = radius,
                Kind = TacticalHazardKind.Grenade,
                DetectedAt = now,
            });
        }

        // 2. Incoming Support Strike rockets
        var rockets = EntityQueryEnumerator<SupportRocketComponent>();
        while (rockets.MoveNext(out var uid, out var rocket))
        {
            if (rocket.Impacted || rocket.Map == MapId.Nullspace)
                continue;

            _hazards.Add(new TacticalHazard
            {
                Source = uid,
                Map = rocket.Map,
                Position = rocket.Target,
                Velocity = Vector2.Zero,
                Radius = 14f,
                Kind = TacticalHazardKind.Rocket,
                DetectedAt = now,
            });
        }

        // 3. Active Mortar Salvos (BOTH sides — gives everyone fair warning to scatter into cover!)
        for (var i = 0; i < _mortars.Count; i++)
        {
            var salvo = _mortars[i];
            _hazards.Add(new TacticalHazard
            {
                Source = salvo.FlareUid ?? EntityUid.Invalid,
                Map = salvo.Map,
                Position = salvo.Center,
                Velocity = Vector2.Zero,
                Radius = 11.5f,
                Kind = TacticalHazardKind.Mortar,
                DetectedAt = now,
            });
        }

        // 3b. Active C4 Breaching Charges on containers/barricades!
        for (var i = 0; i < _breachCharges.Count; i++)
        {
            var charge = _breachCharges[i];
            _hazards.Add(new TacticalHazard
            {
                Source = charge.ChargeUid,
                Map = charge.Map,
                Position = charge.Position,
                Velocity = Vector2.Zero,
                Radius = 7.5f,
                Kind = TacticalHazardKind.Grenade,
                DetectedAt = now,
            });
        }

        // 4. Landed airstrike support flares
        var flares = EntityQueryEnumerator<SupportFlareComponent, TransformComponent>();
        while (flares.MoveNext(out var uid, out var flare, out var xform))
        {
            if (!flare.Landed || xform.MapID == MapId.Nullspace)
                continue;

            _hazards.Add(new TacticalHazard
            {
                Source = uid,
                Map = xform.MapID,
                Position = _transform.GetWorldPosition(xform),
                Velocity = Vector2.Zero,
                Radius = 11f,
                Kind = TacticalHazardKind.Flare,
                DetectedAt = now,
            });
        }

        // 5. Moving ACV-30 armored vehicles (narrow front crush corridor)
        var vehicles = EntityQueryEnumerator<Acv30VehicleComponent, TransformComponent>();
        while (vehicles.MoveNext(out var uid, out var veh, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            var pos = _transform.GetWorldPosition(xform);
            var fwd = _transform.GetWorldRotation(xform).ToWorldVec();
            var dangerCenter = pos + fwd * 2.6f;

            _hazards.Add(new TacticalHazard
            {
                Source = uid,
                Map = xform.MapID,
                Position = dangerCenter,
                Velocity = fwd * veh.Speed,
                Radius = 4.4f,
                Kind = TacticalHazardKind.Vehicle,
                DetectedAt = now,
            });
        }

        // 6. Nuclear Reactor core state
        _reactorPos = null;
        _reactorMap = MapId.Nullspace;
        _reactorDooming = false;
        _reactorUnderThreat = false;

        var reactors = EntityQueryEnumerator<NestationReactorCoreComponent, TransformComponent>();
        while (reactors.MoveNext(out var uid, out var core, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            var pos = _transform.GetWorldPosition(xform);
            _reactorPos = pos;
            _reactorMap = xform.MapID;
            _reactorDooming = core.Dooming && !core.Exploded;

            if (_reactorDooming)
            {
                _hazards.Add(new TacticalHazard
                {
                    Source = uid,
                    Map = xform.MapID,
                    Position = pos,
                    Velocity = Vector2.Zero,
                    Radius = 26f,
                    Kind = TacticalHazardKind.Reactor,
                    DetectedAt = now,
                });
            }

            if (CountEnemiesNear("north", pos, xform.MapID, 28f, now, 14f) > 0)
                _reactorUnderThreat = true;

            break;
        }
    }

    public bool TryGetImmediateHazard(Vector2 pos, MapId map, out TacticalHazard worstHazard)
    {
        worstHazard = default;
        var found = false;
        var highestSeverity = 0f;

        for (var i = 0; i < _hazards.Count; i++)
        {
            var h = _hazards[i];
            if (h.Map != map)
                continue;

            var dist = (h.Position - pos).Length();
            if (dist > h.Radius)
                continue;

            var severity = (1f - dist / h.Radius) * (h.Kind switch
            {
                TacticalHazardKind.Rocket => 3.2f,
                TacticalHazardKind.Mortar => 2.9f,
                TacticalHazardKind.Grenade => 2.7f,
                TacticalHazardKind.Reactor => 2.4f,
                TacticalHazardKind.Flare => 1.9f,
                TacticalHazardKind.Vehicle => 1.5f,
                _ => 1f,
            });

            if (severity > highestSeverity)
            {
                highestSeverity = severity;
                worstHazard = h;
                found = true;
            }
        }

        return found;
    }

    public bool IsPositionHazardous(Vector2 pos, MapId map, float margin = 0.5f)
    {
        for (var i = 0; i < _hazards.Count; i++)
        {
            var h = _hazards[i];
            if (h.Map != map)
                continue;

            var r = h.Radius + margin;
            if ((h.Position - pos).LengthSquared() <= r * r)
                return true;
        }

        return false;
    }

    public bool TryGetReactorState(out Vector2 pos, out MapId map, out bool dooming, out bool underThreat)
    {
        if (_reactorPos is { } p)
        {
            pos = p;
            map = _reactorMap;
            dooming = _reactorDooming;
            underThreat = _reactorUnderThreat;
            return true;
        }

        pos = default;
        map = MapId.Nullspace;
        dooming = false;
        underThreat = false;
        return false;
    }

    private void PruneIntelAndReservations(TimeSpan now)
    {
        foreach (var dict in _intel.Values)
        {
            List<EntityUid>? remove = null;
            foreach (var (uid, contact) in dict)
            {
                if (!Exists(uid)
                    || (HasComp<MobStateComponent>(uid) && _mobState.IsDead(uid))
                    || (now - contact.LastSeen).TotalSeconds > ContactExpireSeconds)
                {
                    remove ??= new List<EntityUid>();
                    remove.Add(uid);
                }
            }

            if (remove != null)
            {
                foreach (var uid in remove)
                    dict.Remove(uid);
            }
        }

        List<EntityUid>? expiredRes = null;
        foreach (var (owner, res) in _coverReservations)
        {
            if (!Exists(owner) || now >= res.Until || _mobState.IsDead(owner))
            {
                expiredRes ??= new List<EntityUid>();
                expiredRes.Add(owner);
            }
        }

        if (expiredRes != null)
        {
            foreach (var owner in expiredRes)
                _coverReservations.Remove(owner);
        }

        foreach (var list in _recentComms.Values)
            list.RemoveAll(c => (now - c.Time).TotalSeconds > 6.0);

        PruneStrongpoints();
    }

    // =========================================================================
    // COMBAT ENGINEER FIELD STRONGPOINTS & CASUALTY AID POSTS
    // =========================================================================

    public void RegisterFieldStrongpoint(
        string team,
        MapId map,
        Vector2 center,
        Vector2 facingDir,
        EntityUid builder,
        List<EntityUid> barricades,
        EntityUid? lightUid,
        TimeSpan now)
    {
        if (barricades.Count == 0)
            return;

        // Cap at 4 active field strongpoints per team (drop oldest entry when front pushes forward!)
        var teamCount = 0;
        var oldestIdx = -1;
        for (var i = 0; i < _strongpoints.Count; i++)
        {
            if (_strongpoints[i].Team == team && _strongpoints[i].Map == map)
            {
                teamCount++;
                if (oldestIdx == -1 || _strongpoints[i].CreatedAt < _strongpoints[oldestIdx].CreatedAt)
                    oldestIdx = i;
            }
        }

        if (teamCount >= 4 && oldestIdx >= 0)
            _strongpoints.RemoveAt(oldestIdx);

        var dir = facingDir.LengthSquared() > 0.01f ? Vector2.Normalize(facingDir) : new Vector2(0f, team == "south" ? -1f : 1f);
        _strongpoints.Add(new FieldStrongpoint
        {
            Id = _nextStrongpointId++,
            Team = team,
            Map = map,
            Center = center,
            FacingDir = dir,
            BehindPos = center - dir * 1.15f,
            CreatedAt = now,
            Builder = builder,
            LightUid = lightUid,
            Barricades = barricades,
        });
    }

    public bool HasFriendlyStrongpointNear(string team, MapId map, Vector2 pos, float radius)
    {
        var rSq = radius * radius;
        for (var i = 0; i < _strongpoints.Count; i++)
        {
            var sp = _strongpoints[i];
            if (sp.Team == team && sp.Map == map && (sp.Center - pos).LengthSquared() <= rSq)
                return true;
        }

        return false;
    }

    public bool TryGetNearestStrongpoint(string team, MapId map, Vector2 pos, float maxRange, out FieldStrongpoint best)
    {
        best = default!;
        var bestDistSq = maxRange * maxRange;
        var found = false;

        for (var i = 0; i < _strongpoints.Count; i++)
        {
            var sp = _strongpoints[i];
            if (sp.Team != team || sp.Map != map)
                continue;

            var anyAlive = false;
            for (var b = 0; b < sp.Barricades.Count; b++)
            {
                if (Exists(sp.Barricades[b]))
                {
                    anyAlive = true;
                    break;
                }
            }

            if (!anyAlive)
                continue;

            var dSq = (sp.BehindPos - pos).LengthSquared();
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = sp;
                found = true;
            }
        }

        return found;
    }

    private void PruneStrongpoints()
    {
        for (var i = _strongpoints.Count - 1; i >= 0; i--)
        {
            var sp = _strongpoints[i];
            sp.Barricades.RemoveAll(b => !Exists(b));
            if (sp.Barricades.Count == 0)
                _strongpoints.RemoveAt(i);
        }
    }

    // =========================================================================
    // DYNAMIC SQUAD FORMATION, MERGING & DUAL-SIDE THEATER COMMAND
    // =========================================================================

    public MarineSquad? GetSquad(int squadId)
    {
        return squadId > 0 && _squads.TryGetValue(squadId, out var squad) ? squad : null;
    }

    public string GetTacticalSummary()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Squads: {_squads.Count}, Strongpoints: {_strongpoints.Count}, Hazards: {_hazards.Count}, Mortars: {_mortars.Count}, C4Breach: {_breachCharges.Count}, NorthCmd: {(_northCommanderDefeated ? "DEFEATED" : (_northCommander != null && Exists(_northCommander.Value) ? "BOSS-ALIVE" : (_northCommanderSystemActive ? "SYSTEM-HQ" : "INACTIVE")))}, SouthCmd: {(_southAiCommanding ? (_southCommander != null && Exists(_southCommander.Value) ? "AI-ALIVE" : "AI-NONE") : "PLAYER-OFFICER")}, ReactorThreat: {_reactorUnderThreat}");

        foreach (var (team, contacts) in _intel)
            sb.AppendLine($"  Intel[{team}]: {contacts.Count} contacts");

        foreach (var squad in _squads.Values)
        {
            var playerTag = squad.PlayerCommander != null ? $" cmd={squad.PlayerOrder}" : string.Empty;
            sb.AppendLine($"  Squad #{squad.Id} [{squad.Team}/{squad.Callsign}:{squad.SquadRole}] members={squad.Members.Count} cas={squad.Casualties} order={squad.Order}{playerTag} morale={squad.Morale:0.00} anchor=({squad.Anchor.X:0.0},{squad.Anchor.Y:0.0}) obj=({squad.ObjectivePos.X:0.0},{squad.ObjectivePos.Y:0.0}) threat={(squad.ThreatPos is { } tp ? $"({tp.X:0.0},{tp.Y:0.0})" : "none")}");
        }

        return sb.ToString();
    }

    public void OnSquadMemberDied(EntityUid uid, MarineComponent comp, TimeSpan now)
    {
        ReleaseCover(uid);

        // Haunting gritty death agony scream / choking death gasp in the streets (throttled for eerie atmosphere!)
        if (now >= _nextDeathScreamAt && Exists(uid))
        {
            _nextDeathScreamAt = now + TimeSpan.FromSeconds(_random.NextFloat(2.2f, 4.2f));
            var spec = _random.Prob(0.50f) ? DeathAgonyScreams : DeathAgonyGasps;
            _audio.PlayPvs(spec, uid, AudioParams.Default.WithVolume(-1.5f).WithPitchScale(_random.NextFloat(0.90f, 1.04f)).WithMaxDistance(22f));
        }

        if (comp.SquadId <= 0 || !_squads.TryGetValue(comp.SquadId, out var squad))
            return;

        squad.Members.Remove(uid);
        squad.Casualties++;
        squad.Morale = MathF.Max(0.15f, squad.Morale - 0.16f);

        if (squad.Leader == uid)
            squad.Leader = null;

        var pos = _transform.GetWorldPosition(uid);
        foreach (var member in squad.Members)
        {
            if (!Exists(member) || !_mobState.IsAlive(member) || !TryComp<MarineComponent>(member, out var mComp))
                continue;

            mComp.Morale = MathF.Max(0.2f, mComp.Morale - 0.12f);

            if ((_transform.GetWorldPosition(member) - pos).Length() < 12f)
            {
                TrySayTactical(member, mComp, TacticalCommsKind.ManDown, null, now);
                break;
            }
        }
    }

    private void UpdateSquads(TimeSpan now)
    {
        // 1. Prune invalid members
        List<int>? deadSquads = null;
        foreach (var (id, squad) in _squads)
        {
            for (var i = squad.Members.Count - 1; i >= 0; i--)
            {
                var m = squad.Members[i];
                if (!Exists(m)
                    || !_mobState.IsAlive(m)
                    || HasComp<ActorComponent>(m)
                    || !TryComp<MarineComponent>(m, out var mc)
                    || mc.Passive
                    || mc.Static
                    || mc.Scene != null
                    || mc.SquadId != id)
                {
                    squad.Members.RemoveAt(i);
                }
            }

            if (squad.Members.Count == 0)
            {
                deadSquads ??= new List<int>();
                deadSquads.Add(id);
            }
        }

        if (deadSquads != null)
        {
            foreach (var id in deadSquads)
                _squads.Remove(id);
        }

        // 2. Assign unassigned mobile soldiers into balanced multi-lane fireteams (each led by its own Squad Leader!)
        var query = EntityQueryEnumerator<MarineComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (comp.Passive || comp.Static || comp.Scene != null || HasComp<ActorComponent>(uid) || !_mobState.IsAlive(uid))
                continue;

            if (comp.SquadId > 0 && _squads.ContainsKey(comp.SquadId))
                continue;

            var pos = _transform.GetWorldPosition(xform);

            // Count active squads for this team so opening waves split into 5-6 distinct squads instead of 2 giant blobs!
            var teamSquadCount = 0;
            foreach (var sq in _squads.Values)
            {
                if (sq.Team == comp.Team && sq.MissionId == comp.MissionId && sq.Map == xform.MapID && sq.Members.Count > 0)
                    teamSquadCount++;
            }

            var softCap = teamSquadCount < 5 ? 3 : MaxSquadSize;

            MarineSquad? bestSquad = null;
            var bestDist = SquadJoinRadius;

            foreach (var squad in _squads.Values)
            {
                if (squad.Team != comp.Team || squad.MissionId != comp.MissionId || squad.Map != xform.MapID)
                    continue;

                if (squad.Members.Count >= softCap)
                    continue;

                var dist = (squad.Anchor - pos).Length();
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestSquad = squad;
                }
            }

            if (bestSquad == null)
            {
                var (role, callsign) = AssignBalancedSquadRole(comp.Team, xform.MapID, pos, comp.TacticalRole);
                bestSquad = new MarineSquad
                {
                    Id = _nextSquadId++,
                    Team = comp.Team,
                    MissionId = comp.MissionId,
                    Callsign = callsign,
                    SquadRole = role,
                    RouteStage = -1,
                    AssignedFlagOrder = -1,
                    Map = xform.MapID,
                    Anchor = pos,
                    ObjectivePos = pos,
                    FlankSide = role == MarineSquadRole.WestFlank ? -1 : role == MarineSquadRole.EastFlank ? 1 : (_random.Prob(0.5f) ? 1 : -1),
                    NextBoundSwitch = now + TimeSpan.FromSeconds(5.0),
                    InitialSize = 1,
                };
                _squads[bestSquad.Id] = bestSquad;
            }

            comp.SquadId = bestSquad.Id;
            comp.IsBoundGroupA = bestSquad.Members.Count % 2 == 0;
            bestSquad.Members.Add(uid);
            bestSquad.InitialSize = Math.Max(bestSquad.InitialSize, bestSquad.Members.Count);
        }

        // 3. Consolidate ONLY lone 1-soldier orphan squads into nearby friendly fireteams (preserves role & lane diversity!)
        MergeDepletedSquads();

        // 4. Gather battlefield landmarks once per cycle (flagpoles & ACV-30s — zero static MG cage escort!)
        var unraisedFlags = new List<(int Order, Vector2 Pos, MapId Map, EntityUid? Raiser, string MissionId)>();
        var capturedFlags = new List<(int Order, Vector2 Pos, MapId Map, EntityUid? Recapper, string MissionId)>();
        var flagQuery = EntityQueryEnumerator<MarineFlagpoleComponent, TransformComponent>();
        while (flagQuery.MoveNext(out _, out var flag, out var fx))
        {
            if (!flag.Raised)
                unraisedFlags.Add((flag.Order, _transform.GetWorldPosition(fx), fx.MapID, flag.Raiser, flag.MissionId));
            else
                capturedFlags.Add((flag.Order, _transform.GetWorldPosition(fx), fx.MapID, flag.RecaptureRaiser, flag.MissionId));
        }

        unraisedFlags.Sort((a, b) => a.Order.CompareTo(b.Order));
        capturedFlags.Sort((a, b) => a.Order.CompareTo(b.Order));

        var activeVehicles = new List<(EntityUid Uid, Vector2 Pos, MapId Map)>();
        var vehQuery = EntityQueryEnumerator<Acv30VehicleComponent, TransformComponent>();
        while (vehQuery.MoveNext(out var vUid, out _, out var vx))
            activeVehicles.Add((vUid, _transform.GetWorldPosition(vx), vx.MapID));

        // 5. Evaluate each squad with asymmetric South (Breakthrough) vs North (Urban Defense & Recapture) doctrines!
        foreach (var squad in _squads.Values)
            UpdateSingleSquad(squad, unraisedFlags, capturedFlags, activeVehicles, now);
    }

    private static readonly MarineSquadRole[] RolePriorityOrder =
    {
        MarineSquadRole.MainAssault,
        MarineSquadRole.WestFlank,
        MarineSquadRole.EastFlank,
        MarineSquadRole.RearInfiltrate,
        MarineSquadRole.EngineerSupport,
        MarineSquadRole.MobileReserve,
    };

    private (MarineSquadRole Role, string Callsign) AssignBalancedSquadRole(string team, MapId map, Vector2 worldPos, MarineRole founderRole)
    {
        var counts = new Dictionary<MarineSquadRole, int>(6);
        foreach (var r in RolePriorityOrder)
            counts[r] = 0;

        foreach (var sq in _squads.Values)
        {
            if (sq.Team == team && sq.Map == map && sq.Members.Count > 0)
                counts[sq.SquadRole] = counts.GetValueOrDefault(sq.SquadRole) + 1;
        }

        var localPos = WorldToLocal(worldPos);
        var chosenRole = MarineSquadRole.MainAssault;
        var bestScore = float.MaxValue;

        for (var i = 0; i < RolePriorityOrder.Length; i++)
        {
            var r = RolePriorityOrder[i];
            var score = counts[r] * 10f + i * 0.25f;

            // Spatial affinity: squads spawning near West/East edges naturally take that flank!
            if (localPos is { } lp)
            {
                if (lp.X <= -96f && r == MarineSquadRole.WestFlank)
                    score -= 4.5f;
                else if (lp.X >= -68f && r == MarineSquadRole.EastFlank)
                    score -= 4.5f;
            }

            if (founderRole == MarineRole.Engineer && r == MarineSquadRole.EngineerSupport)
                score -= 3.5f;

            if (score < bestScore)
            {
                bestScore = score;
                chosenRole = r;
            }
        }

        var baseName = team == "south"
            ? chosenRole switch
            {
                MarineSquadRole.MainAssault => "АЛЬФА",
                MarineSquadRole.WestFlank => "БРАВО",
                MarineSquadRole.EastFlank => "ЧАРЛИ",
                MarineSquadRole.EngineerSupport => "ДЕЛЬТА",
                MarineSquadRole.RearInfiltrate => "ЭХО",
                MarineSquadRole.MobileReserve => "ФОКСТРОТ",
                _ => "АЛЬФА",
            }
            : chosenRole switch
            {
                MarineSquadRole.MainAssault => "ГРАНИТ",
                MarineSquadRole.WestFlank => "БУРЯ",
                MarineSquadRole.EastFlank => "ВИХРЬ",
                MarineSquadRole.RearInfiltrate => "ПРИЗРАК",
                MarineSquadRole.EngineerSupport => "БАСТИОН",
                MarineSquadRole.MobileReserve => "МОЛОТ",
                _ => "ГРАНИТ",
            };

        var idx = counts[chosenRole] + 1;
        var callsign = idx <= 1 ? baseName : $"{baseName}-{idx}";
        return (chosenRole, callsign);
    }

    private Vector2 GetLaneWaypointWorld(Vector2[] laneLocal, MarineSquad squad, Vector2 fallbackWorld)
    {
        if (_theaterGrid is not { } gridUid || !Exists(gridUid) || laneLocal.Length == 0)
            return fallbackWorld;

        if (squad.RouteStage < 0)
        {
            var localAnchor = Vector2.Transform(squad.Anchor, _transform.GetInvWorldMatrix(gridUid));
            var bestIdx = 0;
            var bestDist = float.MaxValue;
            for (var i = 0; i < laneLocal.Length; i++)
            {
                var d = (laneLocal[i] - localAnchor).Length();
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }

            squad.RouteStage = Math.Min(bestIdx + 1, laneLocal.Length - 1);
        }

        var idx = Math.Clamp(squad.RouteStage, 0, laneLocal.Length - 1);
        var wpWorld = _transform.ToMapCoordinates(new EntityCoordinates(gridUid, laneLocal[idx])).Position;
        var leaderPos = squad.Leader is { } ldr && Exists(ldr) ? _transform.GetWorldPosition(ldr) : squad.Anchor;

        if ((wpWorld - leaderPos).Length() <= 8.5f || (wpWorld - squad.Anchor).Length() <= 9.5f)
        {
            if (idx < laneLocal.Length - 1)
            {
                squad.RouteStage = idx + 1;
                wpWorld = _transform.ToMapCoordinates(new EntityCoordinates(gridUid, laneLocal[squad.RouteStage])).Position;
            }
        }

        return wpWorld;
    }

    private int CountFriendlySquadsNearPoint(MarineSquad self, Vector2 point, float radius = 20f)
    {
        var count = 0;
        var rSq = radius * radius;
        foreach (var other in _squads.Values)
        {
            if (other.Id == self.Id || other.Team != self.Team || other.Map != self.Map || other.Members.Count == 0)
                continue;

            if ((other.ObjectivePos - point).LengthSquared() <= rSq || (other.Anchor - point).LengthSquared() <= rSq)
                count++;
        }

        return count;
    }

    private void MergeDepletedSquads()
    {
        if (_squads.Count < 2)
            return;

        var ids = new List<int>(_squads.Keys);
        var removed = new HashSet<int>();

        for (var i = 0; i < ids.Count; i++)
        {
            var srcId = ids[i];
            // Only absorb lone 1-soldier orphan squads so 2+ soldier flanking/infiltration squads stay intact!
            if (removed.Contains(srcId) || !_squads.TryGetValue(srcId, out var src) || src.Members.Count != 1)
                continue;

            MarineSquad? bestDst = null;
            var bestDist = 18f;

            for (var j = 0; j < ids.Count; j++)
            {
                var dstId = ids[j];
                if (dstId == srcId || removed.Contains(dstId) || !_squads.TryGetValue(dstId, out var dst))
                    continue;

                if (dst.Team != src.Team || dst.MissionId != src.MissionId || dst.Map != src.Map)
                    continue;

                if (dst.Members.Count + src.Members.Count > MaxSquadSize)
                    continue;

                if (dst.Members.Count < src.Members.Count || (dst.Members.Count == src.Members.Count && dstId > srcId))
                    continue;

                var dist = (dst.Anchor - src.Anchor).Length();
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestDst = dst;
                }
            }

            if (bestDst == null)
                continue;

            foreach (var member in src.Members)
            {
                if (TryComp<MarineComponent>(member, out var mc))
                    mc.SquadId = bestDst.Id;

                bestDst.Members.Add(member);
            }

            bestDst.InitialSize = Math.Max(bestDst.InitialSize, bestDst.Members.Count);
            src.Members.Clear();
            removed.Add(srcId);
        }

        foreach (var id in removed)
            _squads.Remove(id);
    }

    private void UpdateSingleSquad(
        MarineSquad squad,
        List<(int Order, Vector2 Pos, MapId Map, EntityUid? Raiser, string MissionId)> unraisedFlags,
        List<(int Order, Vector2 Pos, MapId Map, EntityUid? Recapper, string MissionId)> capturedFlags,
        List<(EntityUid Uid, Vector2 Pos, MapId Map)> activeVehicles,
        TimeSpan now)
    {
        if (squad.Members.Count == 0)
            return;

        var sumPos = Vector2.Zero;
        EntityUid? bestLeader = null;
        var bestRank = -1;
        var avgSuppression = 0f;
        var woundedCount = 0;
        var hasEliteOrQrf = false;

        for (var i = 0; i < squad.Members.Count; i++)
        {
            var m = squad.Members[i];
            sumPos += _transform.GetWorldPosition(m);

            if (!TryComp<MarineComponent>(m, out var mc))
                continue;

            mc.IsBoundGroupA = i % 2 == 0;
            if (mc.TacticalRole == MarineRole.Elite || mc.IsQrfUnit)
                hasEliteOrQrf = true;

            var rank = mc.TacticalRole switch
            {
                MarineRole.Officer => 100,
                MarineRole.Elite => 80,
                MarineRole.Rifleman => 50,
                MarineRole.Assault => 45,
                MarineRole.Marksman => 40,
                MarineRole.Breacher => 35,
                MarineRole.Police => 30,
                MarineRole.Medic => 20,
                _ => 10,
            };

            if (mc.CanLeadSquad)
                rank += 25;
            if (m == squad.Leader)
                rank += 15;

            if (rank > bestRank)
            {
                bestRank = rank;
                bestLeader = m;
            }

            if (TryComp<FirefightComponent>(m, out var ff))
                avgSuppression += ff.Suppression;

            if (now - mc.LastDamaged < TimeSpan.FromSeconds(6))
                woundedCount++;
        }

        squad.Anchor = sumPos / squad.Members.Count;
        squad.Leader = bestLeader;
        avgSuppression /= squad.Members.Count;

        var hasOfficer = bestLeader is { } ldr
                         && TryComp<MarineComponent>(ldr, out var ldrComp)
                         && ldrComp.TacticalRole == MarineRole.Officer;

        var moraleTarget = hasOfficer ? 1.0f : 0.86f;
        moraleTarget -= avgSuppression * 0.32f;
        moraleTarget -= (float) woundedCount / Math.Max(1, squad.Members.Count) * 0.22f;
        squad.Morale = MathHelper.Lerp(squad.Morale, Math.Clamp(moraleTarget, 0.2f, 1.0f), 0.16f);

        // Expire stale player command override
        if (squad.PlayerCommander is { } pc && (now >= squad.PlayerOrderUntil || !Exists(pc) || !_mobState.IsAlive(pc)))
        {
            squad.PlayerCommander = null;
            squad.PlayerOrder = PlayerCommandKind.None;
            squad.PlayerOrderUntil = TimeSpan.Zero;
        }

        // Expire focus target
        if (squad.FocusTarget is { } ft && (now >= squad.FocusUntil || !Exists(ft) || (HasComp<MobStateComponent>(ft) && _mobState.IsDead(ft))))
            squad.FocusTarget = null;

        // Locate primary threat for the squad (wider 44m search so North squads actually react to nearby street battles!)
        var nearestContact = GetNearestContact(squad.Team, squad.Anchor, squad.Map, squad.Team == "north" ? 44f : 38f, 12f, now);
        if (nearestContact != null)
        {
            squad.ThreatPos = nearestContact.Position;
            squad.PrimaryThreat = nearestContact.Target;
            squad.LastCombat = now;

            // Officer focus fire designation & mortar strike check!
            if (hasOfficer && bestLeader is { } offUid && TryComp<MarineComponent>(offUid, out var offComp))
            {
                if (squad.FocusTarget == null && (nearestContact.IsPlayer || nearestContact.IsEmplacement || nearestContact.IsElite))
                {
                    squad.FocusTarget = nearestContact.Target;
                    squad.FocusUntil = now + TimeSpan.FromSeconds(10);
                    TrySayTactical(offUid, offComp, TacticalCommsKind.OfficerFocus, nearestContact.Position, now);
                }

                if (squad.Team == "north")
                    TryCallNorthMortarStrike(offUid, offComp, nearestContact.Position, squad.Map, now);
            }
        }
        else if ((now - squad.LastCombat).TotalSeconds > 14.0)
        {
            squad.ThreatPos = null;
            squad.PrimaryThreat = null;
        }

        // Bounding overwatch swap timer
        if (squad.ThreatPos != null && now >= squad.NextBoundSwitch)
        {
            squad.BoundPhaseA = !squad.BoundPhaseA;
            squad.NextBoundSwitch = now + TimeSpan.FromSeconds(_random.NextFloat(4.0f, 6.0f));
        }

        if (now < squad.NextOrderEval)
            return;

        squad.NextOrderEval = now + TimeSpan.FromSeconds(0.85);
        var prevOrder = squad.Order;

        if (squad.Team == "south")
            EvaluateSouthOrders(squad, unraisedFlags, capturedFlags, activeVehicles, avgSuppression, now);
        else
            EvaluateNorthOrders(squad, unraisedFlags, capturedFlags, activeVehicles, avgSuppression, hasEliteOrQrf, now);

        // Leader vocalizes tactical shifts & Officer blows trench whistle on counter-attack!
        if (squad.Order != prevOrder && squad.Leader is { } leaderUid
            && TryComp<MarineComponent>(leaderUid, out var leaderComp)
            && (now - squad.LastOrderShout).TotalSeconds >= 6.5)
        {
            squad.LastOrderShout = now;

            if (squad.Team == "north" && leaderComp.TacticalRole == MarineRole.Officer
                && squad.Order is MarineSquadOrder.QrfCounterAttack or MarineSquadOrder.PincerAttack
                && now >= leaderComp.NextOfficerWhistleAt)
            {
                leaderComp.NextOfficerWhistleAt = now + TimeSpan.FromSeconds(30f);
                _audio.PlayPvs(OfficerWhistleSound, leaderUid, AudioParams.Default.WithVolume(-1f));
            }

            var comm = squad.Order switch
            {
                MarineSquadOrder.PincerAttack => TacticalCommsKind.PincerMove,
                MarineSquadOrder.FlankLeft or MarineSquadOrder.FlankRight or MarineSquadOrder.DeepInfiltrate => TacticalCommsKind.OrderFlank,
                MarineSquadOrder.QrfCounterAttack => TacticalCommsKind.QrfMoving,
                MarineSquadOrder.Ambush => TacticalCommsKind.AmbushReady,
                MarineSquadOrder.Assault or MarineSquadOrder.BoundingOverwatch => TacticalCommsKind.OrderAttack,
                MarineSquadOrder.TacticalRetreat => TacticalCommsKind.OrderRetreat,
                MarineSquadOrder.HoldSector or MarineSquadOrder.HoldStrongpoint or MarineSquadOrder.DefendReactor or MarineSquadOrder.GuardEmplacement => TacticalCommsKind.OrderHold,
                MarineSquadOrder.EscortVehicle => TacticalCommsKind.AcvEscort,
                _ => (TacticalCommsKind?) null,
            };

            if (comm != null)
                TrySayTactical(leaderUid, leaderComp, comm.Value, squad.ThreatPos, now);
        }
    }

    private void EvaluateSouthOrders(
        MarineSquad squad,
        List<(int Order, Vector2 Pos, MapId Map, EntityUid? Raiser, string MissionId)> unraisedFlags,
        List<(int Order, Vector2 Pos, MapId Map, EntityUid? Recapper, string MissionId)> capturedFlags,
        List<(EntityUid Uid, Vector2 Pos, MapId Map)> activeVehicles,
        float avgSuppression,
        TimeSpan now)
    {
        // Priority 0: Explicit Player Voice/Radio/Tactical Map Command overrides autonomous orders!
        if (squad.PlayerCommander is { } cmdPlayer && Exists(cmdPlayer) && _mobState.IsAlive(cmdPlayer) && now < squad.PlayerOrderUntil)
        {
            squad.SupportedPlayer = cmdPlayer;
            squad.ObjectivePos = squad.PlayerOrder == PlayerCommandKind.Follow
                ? _transform.GetWorldPosition(cmdPlayer)
                : squad.PlayerOrderPos;

            squad.Order = squad.PlayerOrder switch
            {
                PlayerCommandKind.Follow => MarineSquadOrder.PlayerFollow,
                PlayerCommandKind.Attack => MarineSquadOrder.PlayerAttack,
                PlayerCommandKind.Hold => MarineSquadOrder.PlayerHold,
                PlayerCommandKind.Suppress => MarineSquadOrder.PlayerSuppress,
                _ => MarineSquadOrder.SupportPlayer,
            };
            return;
        }

        // Gather all unraised & captured mission flags on this map
        var missionUnraised = new List<(int Order, Vector2 Pos, EntityUid? Raiser)>();
        for (var i = 0; i < unraisedFlags.Count; i++)
        {
            if (unraisedFlags[i].MissionId == squad.MissionId && unraisedFlags[i].Map == squad.Map)
                missionUnraised.Add((unraisedFlags[i].Order, unraisedFlags[i].Pos, unraisedFlags[i].Raiser));
        }

        var missionCaptured = new List<(int Order, Vector2 Pos, EntityUid? Recapper)>();
        for (var i = 0; i < capturedFlags.Count; i++)
        {
            if (capturedFlags[i].MissionId == squad.MissionId && capturedFlags[i].Map == squad.Map)
                missionCaptured.Add((capturedFlags[i].Order, capturedFlags[i].Pos, capturedFlags[i].Recapper));
        }

        Vector2? nextFlagPos = missionUnraised.Count > 0 ? missionUnraised[0].Pos : null;
        int nextFlagOrder = missionUnraised.Count > 0 ? missionUnraised[0].Order : -1;

        // Locate East Flag (Order == 2) if still unraised
        Vector2? eastFlagPos = null;
        for (var i = 0; i < missionUnraised.Count; i++)
        {
            if (missionUnraised[i].Order == 2)
            {
                eastFlagPos = missionUnraised[i].Pos;
                break;
            }
        }

        // Check if a friendly South player is nearby (primarily MobileReserve supports live players, others stay on lane!)
        EntityUid? nearPlayer = null;
        var nearPlayerDist = squad.SquadRole == MarineSquadRole.MobileReserve ? 34f : 14f;
        var players = EntityQueryEnumerator<ActorComponent, MobStateComponent, TransformComponent>();
        while (players.MoveNext(out var pUid, out _, out var state, out var pXform))
        {
            if (pXform.MapID != squad.Map || state.CurrentState != MobState.Alive || !_reaction.IsSouthPlayer(pUid))
                continue;

            var pPos = _transform.GetWorldPosition(pXform);
            if (IsInsideSouthBase(pPos))
                continue;

            var d = (pPos - squad.Anchor).Length();
            if (d < nearPlayerDist)
            {
                nearPlayerDist = d;
                nearPlayer = pUid;
            }
        }

        squad.SupportedPlayer = nearPlayer;

        // Check nearby allied ACV-30 armored vehicle (MainAssault & MobileReserve escort armor!)
        squad.EscortVehicle = null;
        if (squad.SquadRole is MarineSquadRole.MainAssault or MarineSquadRole.MobileReserve)
        {
            for (var i = 0; i < activeVehicles.Count; i++)
            {
                if (activeVehicles[i].Map == squad.Map && (activeVehicles[i].Pos - squad.Anchor).Length() < 16f)
                {
                    squad.EscortVehicle = activeVehicles[i].Uid;
                    break;
                }
            }
        }

        // =====================================================================
        // ROLE-SPECIFIC MULTI-LANE MISSION ASSIGNMENT (NO 30v30 CENTER BLOB!)
        // =====================================================================
        var fallbackTarget = nextFlagPos ?? _northBasePos;
        squad.AssignedFlagOrder = nextFlagOrder;

        switch (squad.SquadRole)
        {
            case MarineSquadRole.WestFlank:
            {
                // Advance down the West Avenue & Reactor road, then hook into the western flank of DPRK defenses!
                var laneWp = GetLaneWaypointWorld(SouthWestLaneLocal, squad, fallbackTarget);
                if (squad.RouteStage >= SouthWestLaneLocal.Length - 1)
                {
                    squad.ObjectivePos = fallbackTarget;
                }
                else
                {
                    squad.ObjectivePos = laneWp;
                    squad.AssignedFlagOrder = -1; // Stay on West corridor until flanking around!
                }

                squad.FlankSide = -1;
                break;
            }

            case MarineSquadRole.EastFlank:
            {
                // Push East Avenue -> capture East Flag 2 (-52.5, 34.5) -> flank eastern wall of DPRK Fortress!
                if (eastFlagPos is { } ef && squad.RouteStage <= 3)
                {
                    var laneWp = GetLaneWaypointWorld(SouthEastLaneLocal, squad, ef);
                    squad.ObjectivePos = (ef - squad.Anchor).Length() < 26f ? ef : laneWp;
                    squad.AssignedFlagOrder = 2;
                }
                else
                {
                    var laneWp = GetLaneWaypointWorld(SouthEastLaneLocal, squad, fallbackTarget);
                    squad.ObjectivePos = squad.RouteStage >= SouthEastLaneLocal.Length - 1 ? fallbackTarget : laneWp;
                    squad.AssignedFlagOrder = squad.RouteStage >= SouthEastLaneLocal.Length - 1 ? nextFlagOrder : -1;
                }

                squad.FlankSide = 1;
                break;
            }

            case MarineSquadRole.RearInfiltrate:
            {
                // Deep Recon/Sabotage: bypass congested front flag via quieter flank to strike next flag / DPRK rear!
                var deepFlag = missionUnraised.Count >= 2 ? missionUnraised[1] : (missionUnraised.Count == 1 ? missionUnraised[0] : (-1, _northBasePos, (EntityUid?) null));
                var flankLane = squad.FlankSide < 0 ? SouthWestLaneLocal : SouthEastLaneLocal;
                var wp = GetLaneWaypointWorld(flankLane, squad, deepFlag.Item2);
                squad.ObjectivePos = squad.RouteStage >= flankLane.Length - 2 ? deepFlag.Item2 : wp;
                squad.AssignedFlagOrder = deepFlag.Item1;
                break;
            }

            case MarineSquadRole.EngineerSupport:
            {
                // Advance to a mid-front tactical crossroads to fortify sandbags & anchor casualty aid!
                var wp = GetLaneWaypointWorld(SouthCenterLaneLocal, squad, fallbackTarget);
                if (nextFlagPos is { } nf && (nf - squad.Anchor).Length() < 18f)
                    squad.ObjectivePos = nf;
                else
                    squad.ObjectivePos = wp;
                break;
            }

            case MarineSquadRole.MobileReserve:
            {
                // 1. Intercept North rear raiders recapturing our captured flags!
                var defendedFlag = false;
                for (var i = 0; i < missionCaptured.Count; i++)
                {
                    if (missionCaptured[i].Recapper != null
                        || CountEnemiesNear("south", missionCaptured[i].Pos, squad.Map, 12f, now, 12f) > 0)
                    {
                        squad.ObjectivePos = missionCaptured[i].Pos;
                        squad.AssignedFlagOrder = -1;
                        defendedFlag = true;
                        break;
                    }
                }

                if (!defendedFlag)
                {
                    if (nearPlayer is { } np)
                    {
                        squad.ObjectivePos = _transform.GetWorldPosition(np);
                    }
                    else if (eastFlagPos is { } ef && CountFriendlySquadsNearPoint(squad, ef, 20f) == 0)
                    {
                        squad.ObjectivePos = ef;
                        squad.AssignedFlagOrder = 2;
                    }
                    else
                    {
                        squad.ObjectivePos = fallbackTarget;
                    }
                }
                break;
            }

            default: // MainAssault (АЛЬФА)
            {
                squad.ObjectivePos = fallbackTarget;
                break;
            }
        }

        // HARD ANTI-BLOBBING SECTOR CAP: max 2 friendly squads per 20m sector!
        if (squad.SquadRole is MarineSquadRole.MainAssault or MarineSquadRole.MobileReserve
            && CountFriendlySquadsNearPoint(squad, squad.ObjectivePos, 20f) >= 2)
        {
            if (eastFlagPos is { } ef && CountFriendlySquadsNearPoint(squad, ef, 20f) < 2)
            {
                squad.ObjectivePos = ef;
                squad.AssignedFlagOrder = 2;
            }
            else
            {
                var altLane = (squad.Id % 2 == 0) ? SouthWestLaneLocal : SouthEastLaneLocal;
                squad.ObjectivePos = GetLaneWaypointWorld(altLane, squad, squad.ObjectivePos);
                squad.AssignedFlagOrder = -1;
            }
        }

        // Out of direct squad combat -> execute assigned lane/role order!
        if (squad.ThreatPos is not { } threat)
        {
            if (squad.EscortVehicle != null)
                squad.Order = MarineSquadOrder.EscortVehicle;
            else if (squad.SquadRole == MarineSquadRole.RearInfiltrate)
                squad.Order = MarineSquadOrder.DeepInfiltrate;
            else if (squad.SquadRole == MarineSquadRole.EngineerSupport && (squad.ObjectivePos - squad.Anchor).Length() < 9f)
                squad.Order = MarineSquadOrder.HoldStrongpoint;
            else if (squad.SquadRole == MarineSquadRole.MobileReserve && nearPlayer != null && nearPlayerDist > 5.5f)
                squad.Order = MarineSquadOrder.SupportPlayer;
            else
                squad.Order = MarineSquadOrder.Advance;
            return;
        }

        var threatDist = (threat - squad.Anchor).Length();
        var enemiesNear = CountEnemiesNear(squad.Team, threat, squad.Map, 12f, now);

        if (squad.Morale < 0.33f && avgSuppression > 0.45f && squad.Members.Count <= 2)
        {
            squad.Order = MarineSquadOrder.TacticalRetreat;
            return;
        }

        // RearInfiltrate only fights enemies directly blocking its path (<14m); otherwise slips past!
        if (squad.SquadRole == MarineSquadRole.RearInfiltrate && threatDist > 14f)
        {
            squad.Order = MarineSquadOrder.DeepInfiltrate;
            return;
        }

        // EngineerSupport anchors sandbags & base-of-fire when threat is ahead
        if (squad.SquadRole == MarineSquadRole.EngineerSupport && threatDist is > 7f and < 20f)
        {
            squad.Order = MarineSquadOrder.HoldStrongpoint;
            return;
        }

        // Flankers execute wide flanking arcs instead of head-on frontal charges!
        if (squad.SquadRole is MarineSquadRole.WestFlank or MarineSquadRole.EastFlank && threatDist is > 6f and < 24f)
        {
            squad.Order = squad.SquadRole == MarineSquadRole.WestFlank
                ? MarineSquadOrder.FlankLeft
                : MarineSquadOrder.FlankRight;
            return;
        }

        var nearTargetFlag = (squad.ObjectivePos - squad.Anchor).Length() < 20f;
        if (nearTargetFlag)
        {
            squad.Order = squad.Members.Count >= 3 && threatDist > 6.0f
                ? MarineSquadOrder.PincerAttack
                : MarineSquadOrder.Assault;
            return;
        }

        if (enemiesNear >= 2 && squad.Members.Count >= 3 && threatDist > 6.5f)
        {
            squad.Order = MarineSquadOrder.PincerAttack;
            return;
        }

        if (avgSuppression > 0.28f || threatDist > 12f)
        {
            squad.Order = MarineSquadOrder.BoundingOverwatch;
            return;
        }

        squad.Order = MarineSquadOrder.Assault;
    }

    private void EvaluateNorthOrders(
        MarineSquad squad,
        List<(int Order, Vector2 Pos, MapId Map, EntityUid? Raiser, string MissionId)> unraisedFlags,
        List<(int Order, Vector2 Pos, MapId Map, EntityUid? Recapper, string MissionId)> capturedFlags,
        List<(EntityUid Uid, Vector2 Pos, MapId Map)> activeVehicles,
        float avgSuppression,
        bool hasEliteOrQrf,
        TimeSpan now)
    {
        // Identify current frontline flag, East flag (2), and fallback next-echelon flag!
        Vector2? frontFlagPos = null;
        Vector2? eastFlagPos = null;
        Vector2? fallbackFlagPos = null;
        for (var i = 0; i < unraisedFlags.Count; i++)
        {
            if (unraisedFlags[i].Map != squad.Map)
                continue;

            if (unraisedFlags[i].Order == 2)
                eastFlagPos = unraisedFlags[i].Pos;

            if (frontFlagPos == null)
                frontFlagPos = unraisedFlags[i].Pos;
            else if (fallbackFlagPos == null)
                fallbackFlagPos = unraisedFlags[i].Pos;
        }

        var defaultDefensePos = frontFlagPos ?? _northBasePos;

        // Priority 1: Nuclear Reactor breach defense (WestFlank + MobileReserve respond aggressively!)
        if (_reactorPos is { } rPos && _reactorMap == squad.Map && _reactorUnderThreat && !_reactorDooming)
        {
            var maxReact = squad.SquadRole is MarineSquadRole.WestFlank or MarineSquadRole.MobileReserve ? 72f : 36f;
            if ((rPos - squad.Anchor).Length() < maxReact && CountFriendlySquadsNearPoint(squad, rPos, 20f) < 2)
            {
                squad.ObjectivePos = rPos;
                squad.Order = MarineSquadOrder.DefendReactor;
                return;
            }
        }

        // Priority 2: Contested flagpole actively being raised right now -> MobileReserve & nearby squads counter-attack!
        for (var i = 0; i < unraisedFlags.Count; i++)
        {
            var fl = unraisedFlags[i];
            if (fl.Map != squad.Map || fl.Raiser == null)
                continue;

            var d = (fl.Pos - squad.Anchor).Length();
            var maxRespond = squad.SquadRole == MarineSquadRole.MobileReserve ? 75f : 36f;
            if (d < maxRespond && CountFriendlySquadsNearPoint(squad, fl.Pos, 20f) < 2)
            {
                squad.ObjectivePos = fl.Pos;
                squad.Order = MarineSquadOrder.QrfCounterAttack;
                return;
            }
        }

        // Priority 2b: Anti-ACV-30 hunter-killer pincer if South brings armored vehicle nearby!
        for (var i = 0; i < activeVehicles.Count; i++)
        {
            if (activeVehicles[i].Map != squad.Map)
                continue;

            var vd = (activeVehicles[i].Pos - squad.Anchor).Length();
            if (vd < 24f && squad.Members.Count >= 2 && CountFriendlySquadsNearPoint(squad, activeVehicles[i].Pos, 18f) < 2)
            {
                squad.ObjectivePos = activeVehicles[i].Pos;
                squad.ThreatPos = activeVehicles[i].Pos;
                squad.Order = MarineSquadOrder.PincerAttack;
                return;
            }
        }

        // =====================================================================
        // NORTH 6-ROLE MULTI-FRONT URBAN DEFENSE & DEEP REAR RAIDS!
        // =====================================================================
        switch (squad.SquadRole)
        {
            case MarineSquadRole.RearInfiltrate:
            {
                // ПРИЗРАК: infiltrate around the flanks behind South lines to RECAPTURE South-held flags or raid South rear!
                Vector2? raidTarget = null;
                for (var i = capturedFlags.Count - 1; i >= 0; i--)
                {
                    if (capturedFlags[i].Map == squad.Map)
                    {
                        raidTarget = capturedFlags[i].Pos;
                        break;
                    }
                }

                var flankLane = squad.FlankSide < 0 ? NorthWestLaneLocal : NorthEastLaneLocal;
                var wp = GetLaneWaypointWorld(flankLane, squad, raidTarget ?? defaultDefensePos);

                if (raidTarget is { } rt && (squad.RouteStage >= flankLane.Length - 2 || (rt - squad.Anchor).Length() < 28f))
                {
                    squad.ObjectivePos = rt;
                    squad.Order = MarineSquadOrder.QrfCounterAttack;
                }
                else
                {
                    squad.ObjectivePos = wp;
                    squad.Order = MarineSquadOrder.DeepInfiltrate;
                }

                // Only break infiltration to fight if ambushed up close (<13m)!
                if (squad.ThreatPos is { } rtThreat && (rtThreat - squad.Anchor).Length() < 13f)
                    squad.Order = MarineSquadOrder.PincerAttack;
                return;
            }

            case MarineSquadRole.WestFlank:
            {
                // БУРЯ: hold & ambush West Avenue / Reactor road, intercepting South БРАВО and hooking South's right flank!
                var wp = GetLaneWaypointWorld(NorthWestLaneLocal, squad, _reactorPos ?? defaultDefensePos);
                squad.ObjectivePos = wp;
                squad.FlankSide = -1;
                break;
            }

            case MarineSquadRole.EastFlank:
            {
                // ВИХРЬ: defend East Flag 2 (-52.5, 34.5) & East Avenue, clashing with South ЧАРЛИ and raiding East rear!
                if (eastFlagPos is { } ef && (ef - squad.Anchor).Length() < 34f)
                {
                    squad.ObjectivePos = ef;
                }
                else
                {
                    squad.ObjectivePos = GetLaneWaypointWorld(NorthEastLaneLocal, squad, eastFlagPos ?? defaultDefensePos);
                }

                squad.FlankSide = 1;
                break;
            }

            case MarineSquadRole.EngineerSupport:
            {
                // БАСТИОН: fortify next-echelon crossroads / DPRK Fortress Gate with sandbag strongpoints!
                var fortSpot = fallbackFlagPos
                               ?? LocalToWorld(new Vector2(-85f, -52f))
                               ?? defaultDefensePos;
                squad.ObjectivePos = fortSpot;
                break;
            }

            case MarineSquadRole.MobileReserve:
            {
                // МОЛОТ: agile QRF — counter-attack captured flags or rush hot theater threats!
                Vector2? recaptureTarget = null;
                for (var i = capturedFlags.Count - 1; i >= 0; i--)
                {
                    if (capturedFlags[i].Map == squad.Map
                        && CountEnemiesNear("north", capturedFlags[i].Pos, squad.Map, 9f, now, 10f) <= 4)
                    {
                        recaptureTarget = capturedFlags[i].Pos;
                        break;
                    }
                }

                if (recaptureTarget is { } capPos)
                {
                    squad.ObjectivePos = capPos;
                    squad.Order = MarineSquadOrder.QrfCounterAttack;
                    return;
                }

                var theaterThreat = GetNearestContact("north", squad.Anchor, squad.Map, 72f, 14f, now);
                if (theaterThreat != null && !IsInsideSouthBase(theaterThreat.Position)
                    && CountFriendlySquadsNearPoint(squad, theaterThreat.Position, 20f) < 2)
                {
                    squad.ObjectivePos = theaterThreat.Position;
                    squad.Order = MarineSquadOrder.QrfCounterAttack;
                    return;
                }

                squad.ObjectivePos = defaultDefensePos;
                break;
            }

            default: // MainAssault (ГРАНИТ)
            {
                squad.ObjectivePos = defaultDefensePos;
                break;
            }
        }

        // HARD ANTI-BLOBBING SECTOR CAP: max 2 North squads per 20m sector!
        if (squad.SquadRole is MarineSquadRole.MainAssault or MarineSquadRole.MobileReserve
            && CountFriendlySquadsNearPoint(squad, squad.ObjectivePos, 20f) >= 2)
        {
            if (eastFlagPos is { } ef && CountFriendlySquadsNearPoint(squad, ef, 20f) < 2)
                squad.ObjectivePos = ef;
            else
            {
                var altLane = (squad.Id % 2 == 0) ? NorthWestLaneLocal : NorthEastLaneLocal;
                squad.ObjectivePos = GetLaneWaypointWorld(altLane, squad, fallbackFlagPos ?? _northBasePos);
            }
        }

        // Active engagement -> Urban Defense, Flanking Pincer, or Fighting Withdrawal!
        if (squad.ThreatPos is { } threat)
        {
            var threatDist = (threat - squad.Anchor).Length();
            var enemiesNear = CountEnemiesNear("north", threat, squad.Map, 14f, now);

            if ((squad.Morale < 0.36f && avgSuppression > 0.38f)
                || (squad.Casualties >= 2 && squad.Members.Count <= 2 && enemiesNear >= 3))
            {
                squad.ObjectivePos = fallbackFlagPos ?? (_reactorPos ?? _northBasePos);
                squad.Order = MarineSquadOrder.TacticalRetreat;
                return;
            }

            if (squad.SquadRole == MarineSquadRole.EngineerSupport && threatDist is > 7f and < 22f)
            {
                squad.Order = MarineSquadOrder.HoldStrongpoint;
                return;
            }

            if (squad.SquadRole is MarineSquadRole.WestFlank or MarineSquadRole.EastFlank && threatDist is > 6f and < 24f)
            {
                squad.Order = MarineSquadOrder.PincerAttack;
                return;
            }

            if (hasEliteOrQrf && threatDist is > 6f and < 28f)
            {
                squad.ObjectivePos = threat;
                squad.Order = squad.Members.Count >= 2 ? MarineSquadOrder.PincerAttack : MarineSquadOrder.QrfCounterAttack;
                return;
            }

            if (squad.Members.Count >= 3 && threatDist is > 6f and < 20f)
            {
                squad.Order = MarineSquadOrder.PincerAttack;
                return;
            }

            squad.Order = MarineSquadOrder.Ambush;
            return;
        }

        // No immediate combat -> advance to assigned lane/fortification and set prepared Ambush or HoldStrongpoint!
        if (squad.SquadRole == MarineSquadRole.EngineerSupport)
        {
            squad.Order = MarineSquadOrder.HoldStrongpoint;
            return;
        }

        squad.Order = (squad.ObjectivePos - squad.Anchor).Length() < 16f
            ? MarineSquadOrder.Ambush
            : MarineSquadOrder.HoldSector;
    }

    // =========================================================================
    // AUTHENTIC AREA-THROTTLED RUSSIAN TACTICAL COMMS ENGINE
    // =========================================================================

    public bool TrySayTactical(
        EntityUid speaker,
        MarineComponent comp,
        TacticalCommsKind kind,
        Vector2? referencePos,
        TimeSpan now,
        bool urgent = false)
    {
        if (!Exists(speaker) || !_mobState.IsAlive(speaker) || HasComp<ActorComponent>(speaker))
            return false;

        if (!urgent && now < comp.NextTacticalVoice)
            return false;

        var xform = Transform(speaker);
        var pos = _transform.GetWorldPosition(xform);
        var team = comp.Team;

        if (!_recentComms.TryGetValue(team, out var log))
        {
            log = new List<(Vector2, MapId, TimeSpan)>();
            _recentComms[team] = log;
        }

        var minAreaCooldown = urgent ? 1.2 : 3.2;
        var areaRadiusSq = urgent ? 10f * 10f : 18f * 18f;
        for (var i = 0; i < log.Count; i++)
        {
            var entry = log[i];
            if (entry.Map == xform.MapID
                && (now - entry.Time).TotalSeconds < minAreaCooldown
                && (entry.Pos - pos).LengthSquared() < areaRadiusSq)
            {
                return false;
            }
        }

        var phrase = PickPhrase(team, kind, pos, referencePos);
        if (string.IsNullOrEmpty(phrase))
            return false;

        // Squad Leaders announce their tactical callsign ([АЛЬФА], [БРАВО], [ЧАРЛИ], [ПРИЗРАК], etc.)!
        if (comp.SquadId > 0 && _squads.TryGetValue(comp.SquadId, out var sq)
            && sq.Leader == speaker
            && !string.IsNullOrEmpty(sq.Callsign)
            && !phrase.StartsWith("ШТАБ", StringComparison.Ordinal)
            && !phrase.StartsWith("КОМБАТ", StringComparison.Ordinal))
        {
            phrase = $"[{sq.Callsign}] {phrase}";
        }

        comp.NextTacticalVoice = now + TimeSpan.FromSeconds(urgent ? 3.5f : _random.NextFloat(8f, 15f));
        log.Add((pos, xform.MapID, now));

        _chat.TrySendInGameICMessage(speaker, phrase, InGameICChatType.Speak, hideChat: false);
        return true;
    }

    public bool TrySayGuardTactical(EntityUid speaker, TacticalCommsKind kind, Vector2? referencePos, TimeSpan now, bool urgent = false)
    {
        if (!Exists(speaker) || !_mobState.IsAlive(speaker) || HasComp<ActorComponent>(speaker))
            return false;

        var xform = Transform(speaker);
        var pos = _transform.GetWorldPosition(xform);
        const string team = "north";

        if (!_recentComms.TryGetValue(team, out var log))
        {
            log = new List<(Vector2, MapId, TimeSpan)>();
            _recentComms[team] = log;
        }

        var minAreaCooldown = urgent ? 1.4 : 3.5;
        for (var i = 0; i < log.Count; i++)
        {
            var entry = log[i];
            if (entry.Map == xform.MapID
                && (now - entry.Time).TotalSeconds < minAreaCooldown
                && (entry.Pos - pos).LengthSquared() < 16f * 16f)
            {
                return false;
            }
        }

        var phrase = PickPhrase(team, kind, pos, referencePos);
        if (string.IsNullOrEmpty(phrase))
            return false;

        log.Add((pos, xform.MapID, now));
        _chat.TrySendInGameICMessage(speaker, phrase, InGameICChatType.Speak, hideChat: false);
        return true;
    }

    private string PickPhrase(string team, TacticalCommsKind kind, Vector2 from, Vector2? target)
    {
        var dir = target is { } t ? CardinalDirectionRu(t - from) : null;
        var south = team == "south";

        return kind switch
        {
            TacticalCommsKind.Contact => south
                ? (dir != null ? _random.Pick(new[] { $"Контакт, {dir}!", $"Противник {dir}, работаю!", $"Вижу цель — {dir}!" })
                    : _random.Pick(new[] { "Контакт! Открываю огонь!", "Противник впереди!" }))
                : (dir != null ? _random.Pick(new[] { $"Южане {dir}! К бою!", $"Враг {dir}! Огонь!", $"Замечен противник, {dir}!" })
                    : _random.Pick(new[] { "Южане! Огонь на поражение!", "Прорыв! К оружию!" })),

            TacticalCommsKind.ContactHeavy => south
                ? _random.Pick(new[] { "Пулемётчик впереди! Прижать огнём и обходим!", "Тяжёлый огонь! Заходим с фланга и закидываем гранатами!", "Пулемётчик работает, режем его с фланга!" })
                : _random.Pick(new[] { "Тяжёлая цель! Сосредоточить огонь!", "Штурмовая группа врага! Взять в клещи!" }),

            TacticalCommsKind.Suppressed => south
                ? _random.Pick(new[] { "Прижат огнём! Не могу поднять голову!", "Плотный огонь, ухожу за укрытие!", "Меня кроют, прикройте!" })
                : _random.Pick(new[] { "Голову не поднять! Прикройте!", "Прижат! Ухожу в здание!", "Плотный огонь, ложись!" }),

            TacticalCommsKind.Suppressing => south
                ? _random.Pick(new[] { "Подавляю! Двигайтесь!", "Прижимаю их огнём, обходите!", "Держу угол, перебегайте!" })
                : _random.Pick(new[] { "Прижимаю их! Заходите с фланга!", "Даю плотный огонь, берите в клещи!", "Крою сектор!" }),

            TacticalCommsKind.Flanking => south
                ? _random.Pick(new[] { "Обхожу с фланга! Прикройте!", "Захожу им в борт!", "Иду на охват!" })
                : _random.Pick(new[] { "Захожу во фланг!", "Обхожу южан дворами!", "Режу им тыл!" }),

            TacticalCommsKind.PincerMove => south
                ? _random.Pick(new[] { "Берём в клещи! Подавляющая — держит, фланговая — обход!", "Разделяемся на клещи, жмём с двух сторон!" })
                : _random.Pick(new[] { "В клещи их! Первые прижимают, вторые — заходим в спину!", "Охват с двух сторон! Не дать им уйти!" }),

            TacticalCommsKind.Reloading => south
                ? _random.Pick(new[] { "Меняю магазин, прикрой!", "Пустой! Перезарядка!", "Перезаряжаюсь, держи сектор!" })
                : _random.Pick(new[] { "Перезарядка! Прикройте!", "Магазин пуст, меняю!", "Меняю рожок!" }),

            TacticalCommsKind.ThrowFrag => south
                ? _random.Pick(new[] { "Граната пошла! Берегись!", "Кидаю осколочную!", "Выкуриваю их гранатой!" })
                : _random.Pick(new[] { "Граната! Ложись!", "Бросаю осколочную!", "Выкуриваю южан гранатой!" }),

            TacticalCommsKind.ThrowFlash => south
                ? _random.Pick(new[] { "Светошумовая пошла! Отвернись!", "Кидаю флешку, заходим!" })
                : _random.Pick(new[] { "Светошумовая! Закрыть глаза, штурмуем!" }),

            TacticalCommsKind.ThrowSmoke => south
                ? _random.Pick(new[] { "Ставлю дым! Прикрываю манёвр!", "Дымовая пошла, работаем под завесой!", "Кидаю дым!" })
                : _random.Pick(new[] { "Ставлю дымовую завесу!", "Дым пошёл! Откатываемся и перегруппируемся!" }),

            TacticalCommsKind.HazardGrenade => _random.Pick(new[] { "ГРАНАТА! В рассыпную!", "Граната! Ложись!", "Осколочная рядом, уходим!" }),
            TacticalCommsKind.HazardStrike => _random.Pick(new[] { "Воздух! Ракетный удар, уходим из зоны!", "Сигнальная шашка! Сейчас накроет, все назад!" }),
            TacticalCommsKind.HazardMortar => _random.Pick(new[] { "МИНОМЁТ! Свистит — все в укрытия!", "МИНОМЁТНЫЙ НАЛЁТ! В здания, живо!", "Красная шашка — миномёт накрывает, уходим!" }),
            TacticalCommsKind.HazardVehicle => _random.Pick(new[] { "Бронетехника! Уходим с дороги!", "БМП идёт, расступись!" }),
            TacticalCommsKind.HazardReactor => _random.Pick(new[] { "Реактор идёт в разнос! Всем срочно отойти от энергоблока!", "Авария на реакторе! Эвакуация из сектора!" }),

            TacticalCommsKind.WoundedSelf => south
                ? _random.Pick(new[] { "Зацепило! Ухожу за укрытие, перевязываюсь!", "Ранен! Накладываю жгут!" })
                : _random.Pick(new[] { "Ранен! Прикройте, перевяжусь!", "Задело! Ухожу за стену!" }),

            TacticalCommsKind.MedicComing => south
                ? _random.Pick(new[] { "Триста! Держись, медик идёт!", "Боец ранен, прикройте — иду вытаскивать!" })
                : _random.Pick(new[] { "Товарищ ранен, иду на помощь!", "Держись, сейчас вытащу!" }),

            TacticalCommsKind.MedicDragStart => _random.Pick(new[] { "Тащу раненого за укрытие! Прикройте!", "Вытаскиваю из-под огня, держись!" }),

            TacticalCommsKind.MedicDone => south
                ? _random.Pick(new[] { "Залатал! Возвращайся в строй!", "Перевязал, можешь работать!" })
                : _random.Pick(new[] { "Перевязал! Держи оружие!", "Жить будешь, в строй!" }),

            TacticalCommsKind.MedicEmpty => _random.Pick(new[] { "Аптечки пустые! Медикаменты кончились — держись в укрытии!", "Последний бинт ушёл, медикаменты на нуле!" }),

            TacticalCommsKind.OfficerFocus => south
                ? _random.Pick(new[] { "Фокус огня по цели!", "Снять приоритетную цель!" })
                : _random.Pick(new[] { "Сосредоточить огонь на цели! Выбить их командира!", "Все стволы по цели!" }),

            TacticalCommsKind.OfficerMortar => _random.Pick(new[] { "Артиллерия! Квадрат по скоплению южан — огонь!", "Миномётная батарея, накрыть цель! Своим отойти!" }),

            TacticalCommsKind.AmbushReady => _random.Pick(new[] { "Занять дома и углы! Ждём их в засаде!", "Тихо, засада! Стреляем залпом, когда выйдут!" }),
            TacticalCommsKind.AmbushSpring => _random.Pick(new[] { "ЗАСАДА! ОГОНЬ ИЗ ВСЕХ СТВОЛОВ!", "ОГОНЬ! ПОПАЛИСЬ!" }),
            TacticalCommsKind.QrfMoving => _random.Pick(new[] { "Резерв — на перехват! Выбиваем южан с сектора!", "Тревога! Контратака во фланг, бегом!", "Прорыв! Бросаем резерв на перехват!" }),
            TacticalCommsKind.CqbBreach => _random.Pick(new[] { "Зачищаем здание! Готовь флешку!", "Враг в доме! Заходим двойкой!" }),
            TacticalCommsKind.AcvEscort => _random.Pick(new[] { "Прикрываем броню! Идём за БМП!", "Работаем под прикрытием ACV-30!" }),
            TacticalCommsKind.MgEvade => _random.Pick(new[] { "Граната в гнездо! Отпрыгиваю!", "Ухожу из гнезда, сейчас рванёт!" }),

            TacticalCommsKind.OrderAttack => south
                ? _random.Pick(new[] { "Отделение, перебежками вперёд! Прикрываем друг друга!", "Не сбавлять темп, штурмуем рубеж!" })
                : _random.Pick(new[] { "В контратаку! Не отдавать рубеж!", "Выбить их с позиций!" }),

            TacticalCommsKind.OrderFlank => south
                ? _random.Pick(new[] { "Охват с фланга! Основная группа — огонь на подавление!", "Обходим их огневую точку!" })
                : _random.Pick(new[] { "Заходите им во фланг! Отрезайте пехоту!", "Охват с фланга, прижать южан!" }),

            TacticalCommsKind.OrderHold => south
                ? _random.Pick(new[] { "Закрепиться по укрытиям! Держать сектора!", "Круговая оборона!" })
                : _random.Pick(new[] { "Держать периметр! Занять здания и укрытия!", "Оборонять объект до последнего!" }),

            TacticalCommsKind.OrderRetreat => south
                ? _random.Pick(new[] { "Слишком плотно! Откатываемся за укрытия, перегруппировка!" })
                : _random.Pick(new[] { "Рубеж прорван! Отходим на следующую линию обороны!", "Организованный отход на второй рубеж!" }),

            TacticalCommsKind.BoundMove => south
                ? _random.Pick(new[] { "Перебегаю! Прикрой!", "Меняю позицию, держи их!" })
                : _random.Pick(new[] { "Меняю огневую точку!", "Перемещаюсь, прикройте!" }),

            TacticalCommsKind.BoundCover => south
                ? _random.Pick(new[] { "На позиции, прикрываю! Пошёл!", "Держу сектор, двигай!" })
                : _random.Pick(new[] { "Закрепился, прикрываю!" }),

            TacticalCommsKind.ManDown => south
                ? _random.Pick(new[] { "У нас двухсотый! Осторожнее!", "Потеряли бойца, держите укрытия!" })
                : _random.Pick(new[] { "Товарищ убит! Отомстим!", "Наш боец пал! Усилить огонь!" }),

            TacticalCommsKind.RemanMg => _random.Pick(new[] { "Пулемётчик убит! Занимаю гнездо!", "Беру пулемёт, прикройте!" }),
            TacticalCommsKind.FlagPush => _random.Pick(new[] { "Прикрываю подъём флага! Держите сектора!", "Флаг берём, не подпускать противника!" }),
            TacticalCommsKind.GuardBackup => _random.Pick(new[] { "Нападение на пост! Тревога, нужно подкрепление!", "Пост под огнём! Всем к бою!" }),

            // Live Player Command Acknowledgments
            TacticalCommsKind.PlayerAckFollow => _random.Pick(new[] { "Так точно! Идём за вами, прикрываем фланги!", "Принято, держим строй за вами!" }),
            TacticalCommsKind.PlayerAckAttack => _random.Pick(new[] { "Так точно! Пошли на штурм!", "Принято! Прижимаем и атакуем!" }),
            TacticalCommsKind.PlayerAckHold => _random.Pick(new[] { "Принято! Занимаем укрытия, держим круговую!", "Так точно, закрепляемся здесь!" }),
            TacticalCommsKind.PlayerAckSmoke => _random.Pick(new[] { "Принято! Кидаю дым!", "Есть, ставлю дымовую завесу!" }),
            TacticalCommsKind.PlayerAckGrenade => _random.Pick(new[] { "Принято! Граната пошла!", "Есть, выкуриваю гранатой!" }),
            TacticalCommsKind.PlayerAckSuppress => _random.Pick(new[] { "Принято! Даю плотный огонь на подавление!", "Есть, крою сектор — обходите!" }),
            TacticalCommsKind.PlayerAckMedic => _random.Pick(new[] { "Держись! Медик уже бежит к тебе!", "Принято, иду оказывать помощь!" }),
            TacticalCommsKind.PlayerAckRelease => _random.Pick(new[] { "Принято, возвращаемся к основной задаче!", "Есть, идём на рубеж!" }),

            // v3.0 C4 Obstacle Breaching & Physical War Commanders
            TacticalCommsKind.BreachPlant => _random.Pick(new[] { "Преграда на пути — ставлю С4! Всем назад!", "Заряд заложен на контейнер! Отходим, сейчас рванёт!", "Подрываю баррикаду, всем в укрытие!" }),
            TacticalCommsKind.BreachClear => _random.Pick(new[] { "Проход открыт! Вперёд!", "Чисто, идём через пролом!" }),
            TacticalCommsKind.CommanderOrderNorth => _random.Pick(new[] { "ШТАБ КНА: Взять южан в двойные клещи! Оба фланга — вперёд!", "ШТАБ КНА: Резервам ударить в борт, артиллерия прикроет!", "ШТАБ КНА: Окружить наступающих! Не отдавать квартал!" }),
            TacticalCommsKind.CommanderOrderSouth => _random.Pick(new[] { "КОМБАТ: Всем отделениям — охват с двух сторон, давим огневую точку!", "КОМБАТ: Фланговые группы — режем их оборону, прорываемся к флагу!" }),
            TacticalCommsKind.CommanderMortarSouth => _random.Pick(new[] { "КОМБАТ: Артиллерия поддержки, накрыть узел обороны северян! Своим отойти!", "КОМБАТ: Запрашиваю миномётный удар по позициям противника!" }),
            TacticalCommsKind.CommanderKilled => "Командующий пал!",
            TacticalCommsKind.CommanderPromoted => _random.Pick(new[] { "Командующий убит — беру управление боем на себя! Всем держать строй!", "Принимаю командование сектором! Продолжаем контратаку!" }),
            TacticalCommsKind.MapOrderAck => _random.Pick(new[] { "Принято по тактической карте! Отделение выдвигается в указанный квадрат!", "Вижу метку на карте — выходим на точку!" }),
            TacticalCommsKind.FlagRecaptureNorth => _random.Pick(new[] { "Отбиваем флаг обратно! Прикройте меня!", "Поднимаю наш флаг — держите периметр!" }),
            TacticalCommsKind.WingmanCover => _random.Pick(new[] { "Прикрываю эвакуацию! Тащи его за укрытие!", "Крою сектор — вытаскивай раненого!" }),
            TacticalCommsKind.PryingDoor => _random.Pick(new[] { "Шлюз обесточен — отжимаю ломом!", "Заело дверь, берусь за лом!", "Вскрываю шлюз ломом, прикройте!" }),
            TacticalCommsKind.EngineerBuildStart => _random.Pick(new[] { "Ставлю полевой опорник из мешков — прикройте меня!", "Возвожу баррикаду и медпункт, держите сектор!" }),
            TacticalCommsKind.EngineerBuildDone => _random.Pick(new[] { "Опорник готов! Занимайте мешки, медики — тащите трёхсотых сюда!", "Баррикада стоит, бросил БК и бинты за мешки — держим оборону!" }),
            TacticalCommsKind.Shellshock => _random.Pick(new[] { "ААА, КОНТУЗИЛО! НИЧЕГО НЕ СЛЫШУ!", "Близко легло... в ушах звенит!", "Контузило, прикройте!" }),
            TacticalCommsKind.WoundedCry => _random.Pick(new[] { "Медика сюда! Зацепило... не бросайте!", "Трёхсотый! Кровью истекаю, помогите!", "Медик! Вытащите меня за мешки!", "Ранен... прикройте..." }),
            TacticalCommsKind.IllumFlare => _random.Pick(new[] { "Даю осветительную шашку! Высвечиваю переулок!", "Освещаю сектор — огонь по силуэтам!" }),
            TacticalCommsKind.FallbackToStrongpoint => _random.Pick(new[] { "Ранен! Откатываюсь за мешки перевязаться!", "Отхожу в опорник к инженерам на перевязку!" }),

            _ => string.Empty,
        };
    }

    private static string CardinalDirectionRu(Vector2 delta)
    {
        if (delta.LengthSquared() < 0.01f)
            return "рядом";

        var angle = MathF.Atan2(delta.Y, delta.X) * (180f / MathF.PI);
        if (angle < 0f)
            angle += 360f;

        return angle switch
        {
            >= 337.5f or < 22.5f => "на востоке",
            >= 22.5f and < 67.5f => "на северо-востоке",
            >= 67.5f and < 112.5f => "на севере",
            >= 112.5f and < 157.5f => "на северо-западе",
            >= 157.5f and < 202.5f => "на западе",
            >= 202.5f and < 247.5f => "на юго-западе",
            >= 247.5f and < 292.5f => "на юге",
            _ => "на юго-востоке",
        };
    }
}

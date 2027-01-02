// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.Chat;
using Content.Shared.Cuffs.Components;
using Content.Shared.Explosion.Components;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Zombies;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private sealed class CadetWanted
    {
        public EntityUid Target;
        public EntityUid IdKey;
        public TimeSpan Until;
    }

    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    private const int CadetMagazine = 10;
    private const float CadetReloadSeconds = 5f;
    private const float CadetCuffRange = 1.5f;

    private static readonly TimeSpan CadetJailTime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CadetMemory = TimeSpan.FromMinutes(10);

    private static readonly SoundSpecifier CadetMagOut = new SoundPathSpecifier("/Audio/Weapons/Guns/MagOut/pistol_magout.ogg");
    private static readonly SoundSpecifier CadetMagIn = new SoundPathSpecifier("/Audio/Weapons/Guns/MagIn/pistol_magin.ogg");
    private static readonly SoundSpecifier CadetRack = new SoundPathSpecifier("/Audio/Weapons/Guns/Cock/pistol_cock.ogg");

    private static readonly HashSet<string> CadetLoyalJobs = new()
    {
        "Captain", "HeadOfPersonnel", "HeadOfSecurity", "Warden", "SecurityOfficer", "SecurityCadet", "Detective",
        "ChiefEngineer", "ChiefMedicalOfficer", "ResearchDirector", "Quartermaster", "CentralCommandOfficial",
        "ERTLeader", "ERTSecurity", "ERTEngineer", "ERTMedical", "ERTChaplain", "ERTJanitor", "DeathSquad",
    };

    private readonly Dictionary<EntityUid, TimeSpan> _lastHit = new();
    private readonly Dictionary<EntityUid, EntityUid> _lastVictim = new();
    private readonly Dictionary<EntityUid, TimeSpan> _lastShot = new();
    private readonly Dictionary<EntityUid, CadetWanted> _wanted = new();
    private readonly Dictionary<EntityUid, TimeSpan> _arrestImmune = new();
    private bool _cadetMoving;
    private TimeSpan _nextCadetUpdate;

    private void InitializeCadets()
    {
        SubscribeLocalEvent<CadetSidearmComponent, ContainerGettingRemovedAttemptEvent>(OnCadetSidearmRemove);
        SubscribeLocalEvent<SecurityCadetComponent, ComponentShutdown>(OnCadetShutdown);
        SubscribeLocalEvent<Content.Shared.GameTicking.RoundRestartCleanupEvent>(ResetCadets);
    }

    private void OnCadetSidearmRemove(EntityUid uid, CadetSidearmComponent comp, ContainerGettingRemovedAttemptEvent args)
    {
        if (!_cadetMoving)
            args.Cancel();
    }

    private void OnCadetShutdown(EntityUid uid, SecurityCadetComponent comp, ComponentShutdown args)
    {
        if (comp.Gun is { } gun && !TerminatingOrDeleted(gun))
        {
            _cadetMoving = true;
            QueueDel(gun);
            _cadetMoving = false;
        }

        comp.Gun = null;
    }

    private void SetupCadet(EntityUid uid, ResidentComponent comp, ResidentSpawnerComponent spawner)
    {
        var now = _timing.CurTime;

        comp.Courage = 0.95f;
        comp.Aggression = 0.55f;
        comp.Traits = (comp.Traits & ~(ResidentTrait.Coward | ResidentTrait.Peaceful | ResidentTrait.Paranoid | ResidentTrait.Lazy)) | ResidentTrait.Brave;

        var cadet = AddComp<SecurityCadetComponent>(uid);
        cadet.Zones = new List<string>(spawner.Routes);
        cadet.NextZoneSwitch = now + TimeSpan.FromSeconds(_random.NextFloat(180f, 300f));

        if (_inventory.TryGetSlotEntity(uid, "pocket1", out var stock))
        {
            _cadetMoving = true;
            Del(stock.Value);
            _cadetMoving = false;
        }

        EquipCadetSidearm(uid, cadet);
        EnsureCadetCuffs(uid);
    }

    private void EquipCadetSidearm(EntityUid uid, SecurityCadetComponent cadet)
    {
        var gun = Spawn("WeaponPistolMk58Cadet", Transform(uid).Coordinates);
        cadet.Gun = gun;
        cadet.Shots = 0;

        _cadetMoving = true;
        var ok = _inventory.TryEquip(uid, gun, "pocket1", true, true)
            || _inventory.TryEquip(uid, gun, "pocket2", true, true)
            || _hands.TryPickupAnyHand(uid, gun, checkActionBlocker: false);
        _cadetMoving = false;

        if (!ok)
        {
            Del(gun);
            cadet.Gun = null;
        }
    }

    private void EnsureCadetCuffs(EntityUid uid)
    {
        if (!_inventory.TryGetSlotEntity(uid, "belt", out var belt))
            return;

        if (StorageHas(belt.Value, item => HasComp<HandcuffComponent>(item)))
            return;

        if (!TryComp<StorageComponent>(belt.Value, out var storage))
            return;

        var cuffs = Spawn("Handcuffs", Transform(uid).Coordinates);
        if (!_container.Insert(cuffs, storage.Container))
            Del(cuffs);
    }

    private void CheckCadetSidearm(EntityUid uid, SecurityCadetComponent cadet)
    {
        if (cadet.Gun is { } gun && !TerminatingOrDeleted(gun))
        {
            var inPocket = (_inventory.TryGetSlotEntity(uid, "pocket1", out var first) && first == gun)
                || (_inventory.TryGetSlotEntity(uid, "pocket2", out var second) && second == gun);

            if (IsHeld(uid, gun) || inPocket)
                return;

            _cadetMoving = true;
            Del(gun);
            _cadetMoving = false;
        }

        EquipCadetSidearm(uid, cadet);
    }

    private bool CadetGunDrawn(EntityUid uid, SecurityCadetComponent cadet)
    {
        return cadet.Gun is { } gun && !TerminatingOrDeleted(gun) && IsHeld(uid, gun);
    }

    private bool DrawSidearm(EntityUid uid, SecurityCadetComponent cadet)
    {
        var now = _timing.CurTime;
        cadet.HolsterAt = now + TimeSpan.FromSeconds(8);

        if (cadet.Gun is not { } gun || TerminatingOrDeleted(gun))
        {
            CheckCadetSidearm(uid, cadet);
            if (cadet.Gun is not { })
                return false;

            gun = cadet.Gun.Value;
        }

        if (IsHeld(uid, gun))
        {
            SetActiveHandOf(uid, gun);
            _combat.SetInCombatMode(uid, true);
            return true;
        }

        var ok = false;
        _cadetMoving = true;
        if (EnsureFreeHand(uid))
        {
            if (_container.IsEntityInContainer(gun))
                _container.TryRemoveFromContainer(gun);

            ok = _hands.TryPickupAnyHand(uid, gun, checkActionBlocker: false);
        }

        _cadetMoving = false;

        if (!ok)
            return false;

        SetActiveHandOf(uid, gun);
        _combat.SetInCombatMode(uid, true);
        return true;
    }

    private void HolsterSidearm(EntityUid uid, SecurityCadetComponent cadet)
    {
        _combat.SetInCombatMode(uid, false);

        if (cadet.Gun is not { } gun || TerminatingOrDeleted(gun) || !IsHeld(uid, gun))
            return;

        _cadetMoving = true;
        if (!_inventory.TryEquip(uid, gun, "pocket1", true, true))
            _inventory.TryEquip(uid, gun, "pocket2", true, true);

        _cadetMoving = false;
    }

    private bool CadetShoot(EntityUid uid, SecurityCadetComponent cadet, TransformComponent xform, EntityUid target, bool miss, TimeSpan now)
    {
        if (cadet.Reloading || now < cadet.NextShot)
            return false;

        if (!CadetGunDrawn(uid, cadet) && !DrawSidearm(uid, cadet))
            return false;

        if (cadet.Gun is not { } gunUid || !TryComp<GunComponent>(gunUid, out var gunComp) || !_gun.CanShoot(gunComp))
            return false;

        var self = _transform.GetWorldPosition(xform);
        var at = _transform.GetWorldPosition(target);

        if (miss)
        {
            var dir = at - self;
            if (dir.LengthSquared() > 0.01f)
            {
                dir = Vector2.Normalize(dir);
                var side = new Vector2(-dir.Y, dir.X);
                at += side * _random.NextFloat(1.2f, 3f) * (_random.Prob(0.5f) ? 1f : -1f);
            }
        }

        EntityCoordinates coords;
        if (_maps.TryFindGridAt(xform.MapID, at, out var gridUid, out var grid))
            coords = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, at));
        else if (xform.MapUid is { } mapUid)
            coords = new EntityCoordinates(mapUid, at);
        else
            return false;

        if (!_gun.AttemptShoot(uid, (gunUid, gunComp), coords, miss ? null : target))
            return false;

        cadet.NextShot = now + TimeSpan.FromSeconds(_random.NextFloat(0.3f, 0.55f));
        cadet.Shots++;

        if (cadet.Shots >= CadetMagazine)
            CadetBeginReload(uid, cadet, now);

        return true;
    }

    private void CadetBeginReload(EntityUid uid, SecurityCadetComponent cadet, TimeSpan now)
    {
        cadet.Reloading = true;
        cadet.ReloadUntil = now + TimeSpan.FromSeconds(CadetReloadSeconds);

        StopMoving(uid);
        _audio.PlayPvs(CadetMagOut, uid);
        _chat.TrySendInGameICMessage(uid, "перезаряжается", InGameICChatType.Emote, false, checkRadioPrefix: false);
    }

    private bool IsLoyal(EntityUid who)
    {
        if (HasComp<SecurityCadetComponent>(who))
            return true;

        if (HasComp<ZombieComponent>(who))
            return false;

        return _idCard.TryFindIdCard(who, out var card)
            && card.Comp.JobPrototype is { } job
            && CadetLoyalJobs.Contains(job.Id);
    }

    private bool HoldsWeapon(EntityUid who)
    {
        foreach (var held in _hands.EnumerateHeld(who))
        {
            if (HasComp<GunComponent>(held) || ItemCategory(held) == "melee")
                return true;
        }

        return false;
    }

    private bool HoldsExplosive(EntityUid who)
    {
        foreach (var held in _hands.EnumerateHeld(who))
        {
            if (HasComp<ExplosiveComponent>(held))
                return true;

            var proto = (MetaData(held).EntityPrototype?.ID ?? string.Empty).ToLowerInvariant();
            if (proto.Contains("grenade") || proto.Contains("explosive") || proto.Contains("c4") || proto.Contains("bomb"))
                return true;
        }

        return false;
    }

    private bool IsCuffed(EntityUid who)
    {
        return TryComp<CuffableComponent>(who, out var cuffable) && cuffable.Container != null && cuffable.CuffedHandCount > 0;
    }

    private EntityUid CadetIdKey(EntityUid who)
    {
        return _inventory.TryGetSlotEntity(who, "id", out var id) ? id.Value : EntityUid.Invalid;
    }

    private bool CadetRecognizes(CadetWanted entry, EntityUid who)
    {
        var samePda = CadetIdKey(who) == entry.IdKey;
        var masked = _inventory.TryGetSlotEntity(who, "mask", out _);
        return samePda || !masked;
    }

    private void CadetRemember(EntityUid target, TimeSpan now)
    {
        _wanted[target] = new CadetWanted
        {
            Target = target,
            IdKey = CadetIdKey(target),
            Until = now + CadetMemory,
        };
    }

    private bool CadetTargeted(EntityUid target, EntityUid except)
    {
        var query = EntityQueryEnumerator<SecurityCadetComponent>();
        while (query.MoveNext(out var other, out var cadet))
        {
            if (other != except && cadet.Offender == target && cadet.Mode != CadetMode.None && _mobState.IsAlive(other))
                return true;
        }

        return false;
    }

    private bool CadetAggressive(EntityUid target, TimeSpan since)
    {
        return _lastHit.TryGetValue(target, out var hit) && hit >= since;
    }

    private bool CadetFired(EntityUid target, TimeSpan since)
    {
        return _lastShot.TryGetValue(target, out var shot) && shot >= since;
    }

    private bool CadetRespond(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, string id, EntityUid? subject, float danger, Stimulus stim, TimeSpan now)
    {
        if (id.Contains("zombie"))
            return true;

        var attackedStim = stim == Stimulus.Attacked || stim == Stimulus.FriendAttacked || stim == Stimulus.FriendKilled;

        if (subject is { } who && who != uid && Exists(who))
        {
            var person = HasComp<HumanoidProfileComponent>(who);

            switch (id)
            {
                case "saw-fight":
                case "friend-attacked":
                case "attacked-person":
                case "attacked-hostile":
                case "thrown-hit":
                case "inject-bad":
                case "feed-poison":
                    BeginIncident(uid, comp, cadet, who, CadetIncident.Fight, now);
                    return true;
                case "saw-kill":
                case "friend-killed":
                    if (person)
                        BeginIncident(uid, comp, cadet, who, CadetIncident.Murder, now);

                    return true;
                case "saw-armed-threat":
                    BeginIncident(uid, comp, cadet, who, CadetIncident.Armed, now);
                    return true;
            }

            if (!person && id.StartsWith("hostile"))
            {
                BeginIncident(uid, comp, cadet, who, CadetIncident.Hostile, now);
                return true;
            }
        }

        if (danger >= 0.3f || attackedStim)
        {
            DrawSidearm(uid, cadet);

            if (subject is { } look && look != uid && Exists(look))
                FaceToward(uid, look);

            return true;
        }

        return false;
    }

    private bool BeginIncident(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityUid target, CadetIncident kind, TimeSpan now)
    {
        if (target == uid || !Exists(target) || !_mobState.IsAlive(target))
        {
            DrawSidearm(uid, cadet);
            return false;
        }

        var person = HasComp<HumanoidProfileComponent>(target);
        if (!person)
        {
            if (HostileId(target) == null && !HasComp<ZombieComponent>(target))
                return false;

            kind = CadetIncident.Hostile;
        }
        else if (kind == CadetIncident.Hostile)
        {
            return false;
        }

        if (cadet.Mode != CadetMode.None || cadet.Fortified)
            return false;

        if (kind == CadetIncident.Hostile)
        {
            DrawSidearm(uid, cadet);
            StartCadetIncident(uid, comp, cadet, target, kind, CadetMode.Fire, now);
            return true;
        }

        var explosive = kind == CadetIncident.Explosive;

        if (!explosive && (HasComp<CadetPrisonerComponent>(target) || (_arrestImmune.TryGetValue(target, out var until) && until > now)))
            return false;

        if (IsLoyal(target) || (!explosive && CadetTargeted(target, uid)))
            return false;

        DrawSidearm(uid, cadet);

        switch (kind)
        {
            case CadetIncident.Fight:
                StartCadetIncident(uid, comp, cadet, target, kind, CadetMode.Warn, now);
                cadet.WarnAt = now;
                cadet.ModeDeadline = now + TimeSpan.FromSeconds(3);
                cadet.ObeyAt = now + TimeSpan.FromSeconds(0.7f);
                Say(uid, comp, "cadet-stop", NameOf(target), force: true);
                break;
            case CadetIncident.Explosive:
                StartCadetIncident(uid, comp, cadet, target, kind, CadetMode.Fire, now);
                Say(uid, comp, "cadet-explosive", NameOf(target), force: true);
                break;
            case CadetIncident.Armed:
                StartCadetIncident(uid, comp, cadet, target, kind, CadetMode.Approach, now);
                Say(uid, comp, "cadet-armed", NameOf(target), force: true);
                break;
            case CadetIncident.Wanted:
                StartCadetIncident(uid, comp, cadet, target, kind, CadetMode.Approach, now);
                Say(uid, comp, "cadet-wanted", NameOf(target), force: true);
                break;
            default:
                StartCadetIncident(uid, comp, cadet, target, kind, CadetMode.Approach, now);
                Say(uid, comp, "cadet-arrest", NameOf(target), force: true);
                break;
        }

        return true;
    }

    private void StartCadetIncident(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, EntityUid target, CadetIncident kind, CadetMode mode, TimeSpan now)
    {
        StopMoving(uid);
        ReleasePose(uid, comp);
        RemComp<NPCMeleeCombatComponent>(uid);

        cadet.Mode = mode;
        cadet.Incident = kind;
        cadet.Offender = target;
        cadet.ModeStarted = now;
        cadet.ModeDeadline = now + TimeSpan.FromSeconds(30);
        cadet.ArrestStarted = now;
        cadet.ObeyRolled = false;
        cadet.Contact = false;
        cadet.Resists = false;
        cadet.ResistRolled = false;
        cadet.CuffTries = 0;
        cadet.CuffStarted = TimeSpan.Zero;
        cadet.EscapeSince = TimeSpan.Zero;
        cadet.EndAfterReload = false;
        cadet.Pursuits = 0;
        cadet.Searched = false;
        CadetStopMarch(cadet);

        comp.State = ResidentState.Fight;
        comp.Target = target;
        comp.Goal = null;
        comp.Walking = false;
        comp.TaskKind = ResidentTaskKind.None;
        comp.TaskTarget = null;
        comp.FightUntil = now + TimeSpan.FromMinutes(10);

        FaceToward(uid, target);
    }

    private void CadetStopPull(EntityUid uid)
    {
        if (_pulling.GetPulling(uid) is { } pulled && TryComp<PullableComponent>(pulled, out var pullable))
            _pulling.TryStopPull(pulled, pullable, uid);
    }

    private void CadetEnd(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TimeSpan now)
    {
        CadetStopPull(uid);

        cadet.Mode = CadetMode.None;
        cadet.Offender = null;
        cadet.Contact = false;
        cadet.Resists = false;
        cadet.ResistRolled = false;
        cadet.ObeyRolled = false;
        cadet.EndAfterReload = false;
        cadet.CuffStarted = TimeSpan.Zero;
        cadet.CuffTries = 0;
        cadet.EscapeSince = TimeSpan.Zero;
        cadet.LostSince = TimeSpan.Zero;
        cadet.StillSince = TimeSpan.Zero;
        cadet.Pursuits = 0;
        cadet.Searched = false;
        CadetStopMarch(cadet);
        cadet.HolsterAt = now + TimeSpan.FromSeconds(6);

        StopMoving(uid);
        comp.State = ResidentState.Idle;
        comp.Target = null;
        comp.Goal = null;
        comp.Walking = true;
        comp.PauseUntil = now + TimeSpan.FromSeconds(1.5f);
        comp.NextPlan = now;
    }

    private void CadetRetire(EntityUid uid, SecurityCadetComponent cadet)
    {
        if (cadet.Gun is { } gun)
        {
            if (!TerminatingOrDeleted(gun))
            {
                _cadetMoving = true;
                Del(gun);
                _cadetMoving = false;
            }

            cadet.Gun = null;
        }

        if (cadet.Mode != CadetMode.None)
        {
            CadetStopPull(uid);
            cadet.Mode = CadetMode.None;
            cadet.Offender = null;
        }

        cadet.Reloading = false;
    }

    private void CadetCalm(EntityUid target, ResidentComponent tcomp, TimeSpan now)
    {
        tcomp.CalmUntil = now + TimeSpan.FromSeconds(60);

        if (tcomp.State == ResidentState.Fight)
            EndFight(target, tcomp, now, false);

        Say(target, tcomp, "cadet-obey", force: true);
    }

    private bool CadetValid(EntityUid? target)
    {
        return target is { } who && Exists(who) && _mobState.IsAlive(who);
    }

    private bool ThinkCadet(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (!TryComp<SecurityCadetComponent>(uid, out var cadet))
            return false;

        if (now >= cadet.NextGunCheck)
        {
            cadet.NextGunCheck = now + TimeSpan.FromSeconds(3);
            if (!cadet.Reloading)
                CheckCadetSidearm(uid, cadet);
        }

        if (cadet.Reloading)
        {
            StopMoving(uid);

            if (cadet.Offender is { } facing && Exists(facing))
                FaceToward(uid, facing);

            if (now < cadet.ReloadUntil)
                return true;

            cadet.Reloading = false;
            cadet.Shots = 0;
            _audio.PlayPvs(CadetMagIn, uid);

            if (cadet.EndAfterReload)
                CadetEnd(uid, comp, cadet, now);

            return true;
        }

        if (_fallenCadets >= FallenCadetsToFortify)
        {
            if (!cadet.Fortified)
                CadetFortify(uid, comp, cadet, now);

            ThinkCadetFortified(uid, cadet, xform, now);
            return true;
        }

        if (ScanCondemned(uid, comp, cadet, xform, now))
            return true;

        if (cadet.Mode != CadetMode.Escort && cadet.Mode != CadetMode.Release
            && cadet.Mode != CadetMode.Pursuit && now >= cadet.NextExplosiveScan)
        {
            cadet.NextExplosiveScan = now + TimeSpan.FromSeconds(0.8f);
            if (ScanExplosives(uid, comp, cadet, xform, now))
                return true;
        }

        if (cadet.Mode == CadetMode.None)
            return ThinkCadetIdle(uid, comp, cadet, xform, now);

        switch (cadet.Mode)
        {
            case CadetMode.Warn:
                ThinkCadetWarn(uid, comp, cadet, xform, now);
                break;
            case CadetMode.Approach:
                ThinkCadetApproach(uid, comp, cadet, xform, now);
                break;
            case CadetMode.Disarm:
                ThinkCadetDisarm(uid, comp, cadet, xform, now);
                break;
            case CadetMode.Cuff:
                ThinkCadetCuff(uid, comp, cadet, xform, now);
                break;
            case CadetMode.Escort:
                ThinkCadetEscort(uid, comp, cadet, xform, now);
                break;
            case CadetMode.Fire:
                ThinkCadetFire(uid, comp, cadet, xform, now);
                break;
            case CadetMode.Pursuit:
                ThinkCadetPursuit(uid, comp, cadet, xform, now);
                break;
            case CadetMode.Release:
                ThinkCadetRelease(uid, comp, cadet, xform, now);
                break;
        }

        return true;
    }

    private bool ThinkCadetIdle(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (now >= cadet.NextWantedScan)
        {
            cadet.NextWantedScan = now + TimeSpan.FromSeconds(1);
            if (ScanWanted(uid, comp, cadet, xform, now))
                return true;
        }

        if (now >= cadet.HolsterAt && CadetGunDrawn(uid, cadet))
            HolsterSidearm(uid, cadet);

        if (cadet.Zones.Count > 1 && now >= cadet.NextZoneSwitch
            && (comp.State == ResidentState.Idle || comp.State == ResidentState.Travel || comp.State == ResidentState.Dwell))
        {
            cadet.NextZoneSwitch = now + TimeSpan.FromSeconds(_random.NextFloat(240f, 420f));
            cadet.ZoneIndex = (cadet.ZoneIndex + 1 + _random.Next(cadet.Zones.Count - 1)) % cadet.Zones.Count;
            comp.Route = cadet.Zones[cadet.ZoneIndex];
            comp.Waypoint = null;
            comp.RouteOrder = int.MinValue;
            comp.State = ResidentState.Idle;
            StopMoving(uid);
        }

        return false;
    }

    private bool ScanExplosives(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        var coords = _transform.GetMapCoordinates(uid, xform);

        foreach (var (other, state) in _lookup.GetEntitiesInRange<MobStateComponent>(coords, SightRange, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other == uid || state.CurrentState != MobState.Alive || !HasComp<HumanoidProfileComponent>(other))
                continue;

            if (!HoldsExplosive(other) || IsLoyal(other) || !_examine.InRangeUnOccluded(uid, other, SightRange))
                continue;

            if (cadet.Mode != CadetMode.None)
            {
                if (cadet.Offender == other && cadet.Mode == CadetMode.Fire)
                    return false;

                CadetAbort(uid, comp, cadet, now);
            }

            BeginIncident(uid, comp, cadet, other, CadetIncident.Explosive, now);
            return cadet.Mode != CadetMode.None;
        }

        return false;
    }

    private void CadetAbort(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TimeSpan now)
    {
        CadetEnd(uid, comp, cadet, now);
    }

    private bool ScanWanted(EntityUid uid, ResidentComponent comp, SecurityCadetComponent cadet, TransformComponent xform, TimeSpan now)
    {
        if (_wanted.Count == 0)
            return false;

        var self = _transform.GetWorldPosition(xform);

        foreach (var entry in _wanted.Values.ToArray())
        {
            if (now >= entry.Until || !Exists(entry.Target) || !_mobState.IsAlive(entry.Target))
            {
                _wanted.Remove(entry.Target);
                continue;
            }

            if (HasComp<CadetPrisonerComponent>(entry.Target))
                continue;

            var other = Transform(entry.Target);
            if (other.MapID != xform.MapID || (_transform.GetWorldPosition(other) - self).Length() > SightRange)
                continue;

            if (!_examine.InRangeUnOccluded(uid, entry.Target, SightRange) || !CadetRecognizes(entry, entry.Target))
                continue;

            if (BeginIncident(uid, comp, cadet, entry.Target, CadetIncident.Wanted, now))
                return true;
        }

        return false;
    }
}

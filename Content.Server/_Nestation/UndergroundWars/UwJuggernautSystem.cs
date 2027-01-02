// Nestation New City CC BY-NC 3.0
using System.Linq;
using Content.Server.Chat.Managers;
using Content.Shared._Nestation.BayonetCharge;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Roles;
using Content.Shared.Station.Systems;
using Robust.Shared.Prototypes;
using Content.Shared.Administration.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Ghost.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwJuggernautSystem : EntitySystem
{
    private static readonly TimeSpan RetryTime = TimeSpan.FromSeconds(1);

    [Dependency] private UwSoundSystem _sound = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private RejuvenateSystem _rejuvenate = default!;
    [Dependency] private UwBoundSystem _bound = default!;
    [Dependency] private UwTeamSystem _team = default!;
    [Dependency] private UwRoundSystem _round = default!;
    [Dependency] private UwScoreSystem _score = default!;
    [Dependency] private StationSpawningSystem _spawning = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private bool _pending;
    private UwTeam _defender;
    private TimeSpan _next;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<UwPointsLockedEvent>(OnLocked);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _pending = false);
    }

    private void OnLocked(ref UwPointsLockedEvent ev)
    {
        _pending = true;
        _defender = UwJobs.Opposite(ev.Attacker);
        _next = _timing.CurTime + RetryTime;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_pending || _timing.CurTime < _next)
            return;

        _next = _timing.CurTime + RetryTime;

        if (_round.Phase is not (UwPhase.Assault or UwPhase.Siege))
        {
            _pending = false;
            return;
        }

        var best = new List<EntityUid>();
        var bestKills = -1;

        var query = EntityQueryEnumerator<UwClassComponent, ActorComponent>();
        while (query.MoveNext(out var uid, out var comp, out _))
        {
            if (HasComp<GhostComponent>(uid) || !_mobState.IsAlive(uid) || _team.GetTeam(uid) != _defender)
                continue;

            var kills = _score.Kills(comp.User);
            if (kills < bestKills)
                continue;

            if (kills > bestKills)
                best.Clear();

            bestKills = kills;
            best.Add(uid);
        }

        if (best.Count == 0)
            return;

        _pending = false;
        Grant(_random.Pick(best));
    }

    public void Request(UwTeam team)
    {
        _pending = true;
        _defender = team;
        _next = _timing.CurTime + RetryTime;
    }

    public void RevertAll()
    {
        _pending = false;

        var mobs = new List<(EntityUid, string)>();
        var query = EntityQueryEnumerator<UwJuggernautComponent, UwClassComponent>();
        while (query.MoveNext(out var uid, out _, out var cls))
        {
            mobs.Add((uid, cls.JobId));
        }

        foreach (var (uid, job) in mobs)
        {
            RemComp<UwJuggernautComponent>(uid);
            if (!_mobState.IsAlive(uid) || !_prototypes.TryIndex<JobPrototype>(job, out var proto))
                continue;

            var items = new List<EntityUid>(_hands.EnumerateHeld(uid));
            var slots = _inventory.GetSlotEnumerator(uid);
            while (slots.MoveNext(out var slot))
            {
                if (slot.ContainedEntity is { } item)
                    items.Add(item);
            }

            foreach (var item in items)
            {
                Del(item);
            }

            _spawning.EquipStartingGear(uid, proto.StartingGear, false);
            _bound.BindAll(uid);
        }
    }

    private void Grant(EntityUid uid)
    {
        EnsureComp<UwJuggernautComponent>(uid);
        _sound.Global("juggernaut", -3f);
        var deep = _defender == UwTeam.Deep;

        _rejuvenate.PerformRejuvenate(uid);
        RemoveOldGear(uid);

        Wear(uid, deep ? "UwJuggernautSuitDeep" : "UwJuggernautSuitSurface", "outerClothing");
        Wear(uid, deep ? "UwJuggernautHelmetDeep" : "UwJuggernautHelmetSurface", "head");
        Arm(uid, deep ? "UwJuggernautGunDeep" : "UwJuggernautGunSurface");

        var team = Loc.GetString(deep ? "uw-team-deep" : "uw-team-surface");
        _chat.DispatchServerAnnouncement(
            Loc.GetString("uw-juggernaut-granted", ("name", Name(uid)), ("team", team)),
            UwColors.Of(_defender));
        _popup.PopupEntity(Loc.GetString("uw-juggernaut-popup"), uid, uid, PopupType.Large);
    }

    private void RemoveOldGear(EntityUid uid)
    {
        var remove = new List<EntityUid>();
        var armor = new List<EntityUid>();

        foreach (var held in _hands.EnumerateHeld(uid))
        {
            if (IsWeapon(held))
                remove.Add(held);
        }

        var slots = _inventory.GetSlotEnumerator(uid);
        while (slots.MoveNext(out var slot))
        {
            if (slot.ContainedEntity is not { } item)
                continue;

            if (IsWeapon(item))
                remove.Add(item);
            else if (slot.ID is "head" or "outerClothing")
                armor.Add(item);

            if (_container.TryGetContainer(item, StorageComponent.ContainerId, out var storage))
                remove.AddRange(storage.ContainedEntities.Where(IsWeapon));
        }

        foreach (var item in remove.Concat(armor))
        {
            Del(item);
        }
    }

    private bool IsWeapon(EntityUid item)
    {
        return HasComp<GunComponent>(item) || HasComp<BayonetChargeComponent>(item);
    }

    private void Wear(EntityUid uid, EntProtoId proto, string slot)
    {
        var item = Spawn(proto, Transform(uid).Coordinates);
        _bound.Bind(item, uid);
        _inventory.TryEquip(uid, item, slot, silent: true, force: true);
    }

    private void Arm(EntityUid uid, EntProtoId proto)
    {
        var gun = Spawn(proto, Transform(uid).Coordinates);
        _bound.Bind(gun, uid);

        if (_hands.TryPickupAnyHand(uid, gun, checkActionBlocker: false))
            return;

        foreach (var held in _hands.EnumerateHeld(uid).ToArray())
        {
            _hands.TryDrop(uid, held, checkActionBlocker: false);

            if (_hands.TryPickupAnyHand(uid, gun, checkActionBlocker: false))
                return;
        }
    }
}

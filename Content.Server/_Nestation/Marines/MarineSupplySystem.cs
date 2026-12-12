// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Shared._Nestation.Marines;
using Content.Shared.Chat;
using Content.Shared.GameTicking;
using Content.Shared.Item;
using Content.Shared.Mobs.Systems;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineSupplySystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private StepTriggerSystem _stepTrigger = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private GameTicker _gameTicker = default!;

    private const int MaxPlayersScale = 15;
    private const float AutoSupplyIntervalSeconds = 300f; // Every 5 minutes!
    private const int AutoSupplyBonusCredits = 350;

    private readonly Dictionary<string, int> _credits = new();
    private TimeSpan _nextUi;
    private TimeSpan _nextAutoSupplyAt;
    private bool _warnedAutoSupply;
    private int _supplyDropNumber;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _credits.Clear();
            _nextAutoSupplyAt = TimeSpan.Zero;
            _warnedAutoSupply = false;
            _supplyDropNumber = 0;
        });
        SubscribeLocalEvent<MarineSupplyLiftComponent, MapInitEvent>(OnLiftInit);
        SubscribeLocalEvent<MarineSupplyConsoleComponent, MarineSupplyBuyMessage>(OnBuy);
        SubscribeLocalEvent<MarineSupplyConsoleComponent, BoundUIOpenedEvent>(OnUiOpened);
    }

    public int PlayerScale()
    {
        return Math.Clamp(_players.PlayerCount, 0, MaxPlayersScale);
    }

    public void InitMission(string missionId, int start, int perPlayer)
    {
        if (_credits.ContainsKey(missionId))
            return;

        _credits[missionId] = start + perPlayer * PlayerScale();
    }

    public int GetCredits(string missionId)
    {
        return _credits.GetValueOrDefault(missionId);
    }

    public void AddCredits(string missionId, int amount)
    {
        _credits[missionId] = GetCredits(missionId) + amount;
    }

    private void OnLiftInit(Entity<MarineSupplyLiftComponent> ent, ref MapInitEvent args)
    {
        SetBlocking(ent, false);
        _stepTrigger.SetActive(ent, false);
        _appearance.SetData(ent, MarineLiftVisuals.State, MarineLiftState.Raised);
    }

    private void OnUiOpened(EntityUid uid, MarineSupplyConsoleComponent comp, BoundUIOpenedEvent args)
    {
        UpdateUi(uid, comp);
    }

    private Entity<MarineSupplyLiftComponent>? FindLift(string missionId)
    {
        var query = EntityQueryEnumerator<MarineSupplyLiftComponent>();
        while (query.MoveNext(out var uid, out var lift))
        {
            if (lift.MissionId == missionId)
                return (uid, lift);
        }

        return null;
    }

    private void OnBuy(EntityUid uid, MarineSupplyConsoleComponent comp, MarineSupplyBuyMessage args)
    {
        if (!_prototypes.TryIndex<MarineSupplyPrototype>(args.Id, out var entry))
            return;

        if (FindLift(comp.MissionId) is not { } lift || lift.Comp.State != MarineLiftState.Raised)
            return;

        if (lift.Comp.Queue.Count + entry.Entities.Count > lift.Comp.MaxQueue)
            return;

        var credits = GetCredits(comp.MissionId);
        if (credits < entry.Price)
            return;

        _credits[comp.MissionId] = credits - entry.Price;
        lift.Comp.Queue.AddRange(entry.Entities);

        if (lift.Comp.DeliveryAt == null)
            lift.Comp.DeliveryAt = _timing.CurTime + TimeSpan.FromSeconds(lift.Comp.DeliveryDelay);

        UpdateUi(uid, comp);
    }

    private void UpdateUi(EntityUid uid, MarineSupplyConsoleComponent comp)
    {
        var credits = GetCredits(comp.MissionId);
        var state = MarineLiftState.Raised;
        var seconds = 0;
        var queued = 0;
        var canOrder = false;

        if (FindLift(comp.MissionId) is { } lift)
        {
            state = lift.Comp.State;
            queued = lift.Comp.Queue.Count;
            canOrder = state == MarineLiftState.Raised && queued < lift.Comp.MaxQueue;

            if (state == MarineLiftState.Raised && lift.Comp.DeliveryAt is { } at)
                seconds = Math.Max(0, (int) Math.Ceiling((at - _timing.CurTime).TotalSeconds));
        }

        _ui.SetUiState(uid, MarineSupplyUiKey.Key, new MarineSupplyUiState(credits, state, seconds, queued, canOrder));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var lifts = EntityQueryEnumerator<MarineSupplyLiftComponent>();

        while (lifts.MoveNext(out var uid, out var lift))
        {
            switch (lift.State)
            {
                case MarineLiftState.Raised:
                    if (lift.DeliveryAt is { } at && now >= at)
                        StartLowering((uid, lift), now);
                    break;

                case MarineLiftState.Lowering:
                    if (now >= lift.StateEnd)
                    {
                        lift.State = MarineLiftState.Lowered;
                        lift.StateEnd = now + TimeSpan.FromSeconds(lift.LoweredTime);
                        SetBlocking((uid, lift), false);
                        _stepTrigger.SetActive(uid, true);
                        _appearance.SetData(uid, MarineLiftVisuals.State, lift.State);
                    }

                    break;

                case MarineLiftState.Lowered:
                    if (now >= lift.StateEnd)
                    {
                        lift.State = MarineLiftState.Raising;
                        lift.StateEnd = now + TimeSpan.FromSeconds(lift.RaiseTime);
                        _stepTrigger.SetActive(uid, false);
                        SetBlocking((uid, lift), true);
                        _appearance.SetData(uid, MarineLiftVisuals.State, lift.State);
                    }

                    break;

                case MarineLiftState.Raising:
                    if (now >= lift.StateEnd)
                        FinishRaising((uid, lift));
                    break;
            }
        }

        if (now < _nextUi)
            return;

        _nextUi = now + TimeSpan.FromSeconds(1);

        // Automated 5-Minute Military Supply Department (initial drop 12s after round start, then every 5 minutes!)
        UpdateAutomatedSupplyDepartment(now);

        var consoles = EntityQueryEnumerator<MarineSupplyConsoleComponent>();
        while (consoles.MoveNext(out var consoleUid, out var console))
        {
            UpdateUi(consoleUid, console);
        }
    }

    private void UpdateAutomatedSupplyDepartment(TimeSpan now)
    {
        if (_gameTicker.RunLevel != GameRunLevel.InRound)
            return;

        if (FindLift("dday") is not { } lift)
            return;

        if (_nextAutoSupplyAt == TimeSpan.Zero)
        {
            // Give initial credits right away during 60s prep & trigger opening ammo/gear delivery in 12s!
            InitMission("dday", 600, 120);
            _nextAutoSupplyAt = now + TimeSpan.FromSeconds(12);
            _warnedAutoSupply = true; // First drop happens quickly at base prep
            return;
        }

        if (!_warnedAutoSupply && (_nextAutoSupplyAt - now).TotalSeconds <= 15.0)
        {
            _warnedAutoSupply = true;
            _chatManager.DispatchServerAnnouncement("ОТДЕЛ ПОСТАВОК: Через 15 секунд на грузовой лифт базы (сектор Карго) прибудет плановая партия боеприпасов, оружия и аптечек — освободите платформу!");
            NotifyCargoQuartermasters("Внимание, лифт карго пошёл вниз за новой партией! Отойдите от платформы!");
        }

        if (now < _nextAutoSupplyAt)
            return;

        _supplyDropNumber++;
        _nextAutoSupplyAt = now + TimeSpan.FromSeconds(AutoSupplyIntervalSeconds);
        _warnedAutoSupply = false;

        var manifest = BuildAutoSupplyManifest(_supplyDropNumber);
        AddCredits("dday", AutoSupplyBonusCredits);

        if (lift.Comp.State == MarineLiftState.Raised)
        {
            lift.Comp.Queue.AddRange(manifest);
            StartLowering(lift, now);
        }
        else
        {
            // Lift is currently mid-cycle for a player order -> spawn crates cleanly beside the lift on Cargo deck!
            var xform = Transform(lift);
            for (var i = 0; i < manifest.Count; i++)
            {
                var col = i % 3;
                var row = (i / 3) % 3;
                var offset = new Vector2(-2.2f - col * 0.65f, -1.0f + row * 0.75f)
                             + new Vector2(_random.NextFloat(-0.15f, 0.15f), _random.NextFloat(-0.15f, 0.15f));
                Spawn(manifest[i], xform.Coordinates.Offset(offset));
            }
        }

        _chatManager.DispatchServerAnnouncement(
            $"ОТДЕЛ ПОСТАВОК: Партия снабжения №{_supplyDropNumber} прибывает на склад базы (сектор Карго)! Патроны, гранаты, аптечки, оружие + {AutoSupplyBonusCredits} кредитов. Следующая поставка через 5 минут.");
        NotifyCargoQuartermasters("Припасы доставлены на склад! Разбирайте магазины, гранаты и боевые аптечки, бойцы!");
    }

    private List<EntProtoId> BuildAutoSupplyManifest(int dropNumber)
    {
        // Rich, battle-ready ammo + ordnance + medical + rotating special weapon drop every 5 minutes!
        var items = new List<EntProtoId>
        {
            "MagazineRifle",
            "MagazineRifle",
            "MagazineRifle",
            "MagazineRifle",
            "MagazineLightRifle",
            "MagazineLightRifle",
            "MagazineLightRifleBox",
            "MagazineLightRifleBox",
            "MagazineShotgun",
            "MagazineShotgun",
            "MagazinePistolSubMachineGun",
            "ExGrenade",
            "ExGrenade",
            "GrenadeFlashBang",
            "MedkitCombatFilled",
            "CombatMedipen",
            "CombatMedipen",
            "Brutepack",
            "Brutepack",
        };

        // Rotating heavy weapon / armor / airstrike support bonus on each 5-minute drop!
        switch (dropNumber % 4)
        {
            case 1:
                items.Add("WeaponShotgunBulldog");
                items.Add("ClothingOuterArmorBulletproof");
                items.Add("SupportTablet");
                items.Add("SupportFlare");
                items.Add("SupportFlare");
                break;
            case 2:
                items.Add("WeaponLauncherRocket");
                items.Add("CartridgeRocket");
                items.Add("CartridgeRocket");
                items.Add("SupportFlare");
                break;
            case 3:
                items.Add("WeaponSniperHristov");
                items.Add("CartridgeAntiMateriel");
                items.Add("CartridgeAntiMateriel");
                items.Add("ClothingHeadHelmetSwat");
                items.Add("SupportFlare");
                break;
            default:
                items.Add("WeaponRifleLecter");
                items.Add("ClothingOuterArmorHeavy");
                items.Add("Defibrillator");
                items.Add("SupportTablet");
                items.Add("SupportFlare");
                break;
        }

        return items;
    }

    private void NotifyCargoQuartermasters(string line)
    {
        var q = EntityQueryEnumerator<MarineComponent>();
        while (q.MoveNext(out var uid, out var comp))
        {
            if (!comp.BaseStaff || comp.BaseStaffRole != "supply" || !_mobState.IsAlive(uid))
                continue;

            _chat.TrySendInGameICMessage(uid, line, InGameICChatType.Speak, hideChat: false);
            return;
        }
    }

    private void SetBlocking(Entity<MarineSupplyLiftComponent> lift, bool blocking)
    {
        if (!TryComp<FixturesComponent>(lift, out var fixtures)
            || !fixtures.Fixtures.TryGetValue("lift", out var fixture))
        {
            return;
        }

        _physics.SetHard(lift, fixture, blocking, fixtures);
    }

    private void StartLowering(Entity<MarineSupplyLiftComponent> lift, TimeSpan now)
    {
        lift.Comp.State = MarineLiftState.Lowering;
        lift.Comp.StateEnd = now + TimeSpan.FromSeconds(lift.Comp.LowerTime);
        SetBlocking(lift, true);
        _appearance.SetData(lift, MarineLiftVisuals.State, lift.Comp.State);

        var xform = Transform(lift);
        var center = _transform.GetMapCoordinates(lift.Owner, xform).Offset(xform.LocalRotation.RotateVec(new Vector2(0.5f, 0f)));

        foreach (var (item, _) in _lookup.GetEntitiesInRange<ItemComponent>(center, 1.9f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (GetSellPrice(item) is { } price)
                AddCredits(lift.Comp.MissionId, price);

            QueueDel(item);
        }
    }

    private int? GetSellPrice(EntityUid item)
    {
        var protoId = MetaData(item).EntityPrototype?.ID;
        if (protoId == null)
            return null;

        foreach (var entry in _prototypes.EnumeratePrototypes<MarineSupplyPrototype>())
        {
            if (entry.Category != "weapons" || entry.Entities.Count != 1)
                continue;

            if (entry.Entities[0].ToString() == protoId)
                return entry.Price / 2;
        }

        return null;
    }

    private void FinishRaising(Entity<MarineSupplyLiftComponent> lift)
    {
        lift.Comp.State = MarineLiftState.Raised;
        lift.Comp.DeliveryAt = null;
        SetBlocking(lift, false);
        _appearance.SetData(lift, MarineLiftVisuals.State, lift.Comp.State);

        var xform = Transform(lift);
        var rotation = xform.LocalRotation;

        for (var i = 0; i < lift.Comp.Queue.Count; i++)
        {
            var tile = i % 6;
            var local = new Vector2(tile % 2, tile / 2 - 1)
                        + new Vector2(_random.NextFloat(-0.2f, 0.2f), _random.NextFloat(-0.2f, 0.2f));
            Spawn(lift.Comp.Queue[i], xform.Coordinates.Offset(rotation.RotateVec(local)));
        }

        lift.Comp.Queue.Clear();
    }
}

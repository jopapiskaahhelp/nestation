// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.Zombies;
using Content.Shared.Mind.Components;
using Content.Server.Chat.Systems;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Server.Nutrition.EntitySystems;
using Content.Shared.Access.Systems;
using Content.Shared.AlertLevel;
using Content.Shared.Buckle;
using Content.Shared.Chat;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Cuffs;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Gravity;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Lock;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Speech;
using Content.Shared.Standing;
using Content.Shared.Strip.Components;
using Content.Shared.Throwing;
using Content.Shared.Station.Systems;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Zombies;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Content.Shared.Chemistry.Events;
using Content.Shared.Nutrition;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private ILocalizationManager _loc = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private NPCSteeringSystem _steering = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private StationSpawningSystem _spawning = default!;
    [Dependency] private IngestionSystem _ingestion = default!;
    [Dependency] private SatiationSystem _satiation = default!;
    [Dependency] private OpenableSystem _openable = default!;
    [Dependency] private SharedEntityStorageSystem _storage = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SmokingSystem _smoking = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!;
    [Dependency] private LockSystem _lock = default!;
    [Dependency] private SharedIdCardSystem _idCard = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedDoorSystem _door = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private SharedCuffableSystem _cuffs = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedSolutionContainerSystem _solution = default!;

    private const float ThinkInterval = 0.4f;
    private const float SightRange = 11f;

    private static readonly string OwnFaction = "NanoTrasen";

    private TimeSpan _nextCleanup;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(NPCSteeringSystem));
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));

        SubscribeLocalEvent<ResidentSpawnerComponent, MapInitEvent>(OnSpawnerMapInit);
        SubscribeLocalEvent<ResidentComponent, ListenEvent>(OnListen);
        SubscribeLocalEvent<ResidentComponent, DamageChangedEvent>(OnSelfDamaged);
        SubscribeLocalEvent<TransformComponent, DamageChangedEvent>(OnAnyDamaged);
        SubscribeLocalEvent<TransformComponent, MobStateChangedEvent>(OnAnyMobState);
        SubscribeLocalEvent<AlertLevelChangedEvent>(OnAlertLevel);
        SubscribeLocalEvent<GravityChangedEvent>(OnGravityChanged);
        SubscribeLocalEvent<ResidentComponent, PullStartedMessage>(OnPulled);
        SubscribeLocalEvent<ResidentComponent, PullStoppedMessage>(OnPullStopped);
        SubscribeLocalEvent<ResidentComponent, ThrowHitByEvent>(OnThrownHit);
        SubscribeLocalEvent<ResidentComponent, TargetBeforeInjectEvent>(OnTargetInjected);
        SubscribeLocalEvent<ResidentComponent, AttemptIngestEvent>(OnAttemptIngested);
        SubscribeLocalEvent<TransformComponent, BeforeStripEvent>(OnBeforeStrip);
        SubscribeLocalEvent<ResidentComponent, BeforeGettingStrippedEvent>(OnBeforeGettingStripped);
        SubscribeLocalEvent<TransformComponent, StrippableDoAfterEvent>(OnStripFinished);

        InitializeCadets();
        InitializeHazards();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_cfg.GetCVar(ResidentCVars.Enabled))
            return;

        var now = _timing.CurTime;

        RefreshWaypoints(now);
        RefreshSpots(now);
        PollGunfire();
        UpdateSpawners(now);
        UpdateCadets(now);

        var query = EntityQueryEnumerator<ResidentComponent, TransformComponent, InputMoverComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform, out var mover))
        {
            if (IsPlayerControlled(uid))
            {
                // A player took the body (ghost role), so drop whatever the AI was still doing with it.
                if (HasComp<NPCSteeringComponent>(uid) || HasComp<NPCMeleeCombatComponent>(uid))
                    StopAll(uid, comp);

                continue;
            }

            if (!_mobState.IsAlive(uid))
            {
                if (TryComp<SecurityCadetComponent>(uid, out var deadCadet))
                    CadetRetire(uid, deadCadet);

                if (comp.State != ResidentState.Idle || HasComp<NPCSteeringComponent>(uid))
                    StopAll(uid, comp);

                mover.CurTickWalkMovement = Vector2.Zero;
                continue;
            }

            if (HasComp<ResidentFinisherComponent>(uid))
            {
                StopMoving(uid);
                mover.CurTickWalkMovement = Vector2.Zero;
                mover.CurTickSprintMovement = Vector2.Zero;
                continue;
            }

            if (HasComp<ZombieComponent>(uid))
            {
                if (HasComp<SecurityCadetComponent>(uid))
                {
                    _fallenCadets++;
                    RemComp<SecurityCadetComponent>(uid);
                }

                if (!HasComp<ResidentZombieComponent>(uid))
                    ConvertToZombie(uid, comp);

                if (TryComp<ZombieMutantComponent>(uid, out var mutant) && mutant.Mutating)
                {
                    StopAll(uid, comp);
                    mover.CurTickWalkMovement = Vector2.Zero;
                    continue;
                }

                ZombieThink(uid, comp, xform, now);
                ApplyWalk(uid, comp, mover);
                continue;
            }

            if (now >= comp.NextThink)
            {
                comp.NextThink = now + TimeSpan.FromSeconds(ThinkInterval + _random.NextFloat(0f, 0.15f));
                Think(uid, comp, xform, now);
            }

            ApplyWalk(uid, comp, mover);
            ApplyMarch(uid, mover);
        }

        if (now >= _nextCleanup)
        {
            _nextCleanup = now + TimeSpan.FromSeconds(30);
            Cleanup(now);
        }
    }

    private bool IsPlayerControlled(EntityUid uid)
    {
        // The mind check keeps the AI off the body of a disconnected player too.
        return HasComp<ActorComponent>(uid) || TryComp<MindContainerComponent>(uid, out var mind) && mind.HasMind;
    }

    private void ApplyWalk(EntityUid uid, ResidentComponent comp, InputMoverComponent mover)
    {
        if (TryComp<SecurityCadetComponent>(uid, out var reloading) && reloading.Reloading)
        {
            mover.CurTickWalkMovement = Vector2.Zero;
            mover.CurTickSprintMovement = Vector2.Zero;
            return;
        }

        if (!HasComp<NPCSteeringComponent>(uid) || comp.Seated)
        {
            mover.CurTickWalkMovement = Vector2.Zero;
            return;
        }

        if (IsObstacleBusy(uid))
        {
            mover.CurTickWalkMovement = Vector2.Zero;
            mover.CurTickSprintMovement = Vector2.Zero;
            return;
        }

        if (comp.Walking && mover.CurTickSprintMovement != Vector2.Zero)
        {
            mover.CurTickWalkMovement = mover.CurTickSprintMovement;
            mover.CurTickSprintMovement = Vector2.Zero;
            return;
        }

        mover.CurTickWalkMovement = Vector2.Zero;
    }

    private bool Busy(ResidentComponent comp)
    {
        return comp.State == ResidentState.Flee
            || comp.State == ResidentState.Fight
            || comp.State == ResidentState.Observe
            || comp.State == ResidentState.Task;
    }

    private void Think(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        FlushPending(uid, comp, now);

        if (HasComp<CadetPrisonerComponent>(uid))
        {
            PrisonerFreeze(uid, comp);
            return;
        }

        HandlePulled(uid, comp, now);
        HandleStrip(uid, comp, now);
        HandleEvade(uid, comp, xform, now);
        comp.Fear = Math.Max(0f, comp.Fear - 0.02f);

        if (_standing.IsDown(uid) || HasComp<Content.Shared.Bed.Sleep.SleepingComponent>(uid))
            return;

        UpdateArea(uid, comp, xform, now);
        UpdateNeeds(uid, comp, xform, now);
        Perceive(uid, comp, xform, now);
        Watchdog(uid, comp, xform, now);

        if (ThinkAir(uid, comp, xform, now))
            return;

        if (ThinkCadet(uid, comp, xform, now))
            return;

        if (IsObstacleBusy(uid) && (comp.State == ResidentState.Travel || comp.State == ResidentState.Task || comp.State == ResidentState.Idle))
        {
            comp.LastMoved = now;
            return;
        }

        switch (comp.State)
        {
            case ResidentState.Flee:
                ThinkFlee(uid, comp, xform, now);
                return;
            case ResidentState.Fight:
                ThinkFight(uid, comp, xform, now);
                return;
            case ResidentState.Observe:
                if (now >= comp.PauseUntil)
                    comp.State = ResidentState.Idle;

                return;
            case ResidentState.Task:
                ThinkTask(uid, comp, xform, now);
                return;
        }

        if (now < comp.PauseUntil)
            return;

        if (comp.HiddenIn != null)
        {
            ThinkHidden(uid, comp, now);
            return;
        }

        if (now >= comp.NextPlan)
        {
            comp.NextPlan = now + TimeSpan.FromSeconds(_random.NextFloat(2.5f, 4f));
            if (Plan(uid, comp, xform, now))
                return;
        }

        if (ThinkOutbreak(uid, comp, xform, now))
            return;

        ThinkRoutine(uid, comp, xform, now);
    }

    private void StopAll(EntityUid uid, ResidentComponent comp)
    {
        _steering.Unregister(uid);
        RemComp<NPCMeleeCombatComponent>(uid);
        comp.State = ResidentState.Idle;
        comp.Goal = null;
        comp.Target = null;
        comp.TaskKind = ResidentTaskKind.None;
        comp.TaskTarget = null;
    }

    private void StopMoving(EntityUid uid)
    {
        _steering.Unregister(uid);
    }

    private void GoTo(EntityUid uid, ResidentComponent comp, EntityCoordinates coords, float range, bool walk)
    {
        comp.Walking = walk;
        var steering = _steering.Register(uid, coords);
        steering.Range = range;
    }

    private void FaceToward(EntityUid uid, EntityUid target)
    {
        var delta = _transform.GetWorldPosition(target) - _transform.GetWorldPosition(uid);
        if (delta.LengthSquared() < 0.01f)
            return;

        _transform.SetWorldRotation(uid, delta.ToWorldAngle());
    }

    private void Cleanup(TimeSpan now)
    {
        var query = EntityQueryEnumerator<ResidentComponent>();
        while (query.MoveNext(out _, out var comp))
        {
            List<(EntityUid, string)>? stale = null;
            foreach (var (key, until) in comp.Cooldowns)
            {
                if (until < now)
                    (stale ??= new()).Add(key);
            }

            if (stale != null)
            {
                foreach (var key in stale)
                    comp.Cooldowns.Remove(key);
            }

            var dead = new List<EntityUid>();
            foreach (var (entity, until) in comp.BadEntities)
            {
                if (until < now || !Exists(entity))
                    dead.Add(entity);
            }

            foreach (var entity in dead)
                comp.BadEntities.Remove(entity);

            var gone = new List<EntityUid>();
            foreach (var entity in comp.Relations.Keys)
            {
                if (!Exists(entity))
                    gone.Add(entity);
            }

            foreach (var entity in gone)
                comp.Relations.Remove(entity);

            PruneKnowledge(comp);
        }
    }

    public string? Phrase(string id, bool female, string target, string item, string area = "")
    {
        var options = new List<string>(5);
        for (var i = 1; i <= 6; i++)
        {
            if (!_loc.TryGetString($"resident-ev-{id}-{i}", out var text, ("target", target), ("item", ResidentCatalog.CategoryNames.GetValueOrDefault(item, item)), ("area", ResidentCatalog.AreaName(area))))
                break;

            options.Add(ResidentText.Gender(text, female));
        }

        return options.Count == 0 ? null : _random.Pick(options);
    }

    public bool Say(EntityUid uid, ResidentComponent comp, string id, string target = "", string item = "", bool force = false, string area = "")
    {
        var now = _timing.CurTime;
        if (!force && now < comp.NextSpeech)
            return false;

        if (!_mobState.IsAlive(uid) || IsPlayerControlled(uid))
            return false;

        var text = Phrase(id, comp.Bio.Female, target, item, area);
        if (text == null)
            return false;

        if (text == comp.LastSaid)
            text = Phrase(id, comp.Bio.Female, target, item, area) ?? text;

        comp.NextSpeech = now + TimeSpan.FromSeconds(_random.NextFloat(2.5f, 4.5f));
        comp.LastSaid = text;
        _chat.TrySendInGameICMessage(uid, text, InGameICChatType.Speak, false, checkRadioPrefix: false);
        return true;
    }

    public void Schedule(ResidentComponent comp, string id, string target, string item, float delay, string area = "")
    {
        comp.Pending.Add(new ResidentPendingLine
        {
            At = _timing.CurTime + TimeSpan.FromSeconds(delay),
            Id = id,
            Target = target,
            Item = item,
            Area = area,
        });
    }

    private void FlushPending(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        for (var i = comp.Pending.Count - 1; i >= 0; i--)
        {
            var line = comp.Pending[i];
            if (line.At > now)
                continue;

            comp.Pending.RemoveAt(i);
            Say(uid, comp, line.Id, line.Target, line.Item, true, line.Area);
        }
    }

    private bool OffCooldown(ResidentComponent comp, EntityUid subject, string id, float seconds)
    {
        var now = _timing.CurTime;
        if (comp.Cooldowns.TryGetValue((subject, id), out var until) && until > now)
            return false;

        comp.Cooldowns[(subject, id)] = now + TimeSpan.FromSeconds(seconds);
        return true;
    }

    private float HealthFraction(EntityUid uid)
    {
        if (!TryComp<DamageableComponent>(uid, out var damageable)
            || !_thresholds.TryGetThresholdForState(uid, MobState.Critical, out var critical)
            || critical.Value <= FixedPoint2.Zero)
        {
            return 1f;
        }

        var total = _damageable.GetPositiveDamage((uid, damageable)).GetTotal();
        return Math.Clamp(1f - total.Float() / critical.Value.Float(), 0f, 1f);
    }

    private string NameOf(EntityUid uid)
    {
        return MetaData(uid).EntityName;
    }

    private const int MaxMemories = 300;

    public void Remember(ResidentComponent comp, string id, string text, EntityUid? subject, float weight)
    {
        var now = _timing.CurTime;

        for (var i = comp.Memories.Count - 1; i >= 0 && i >= comp.Memories.Count - 40; i--)
        {
            var old = comp.Memories[i];
            if (old.Id != id || old.Subject != subject || old.Area != comp.Area || now - old.Last > TimeSpan.FromSeconds(120))
                continue;

            old.Count++;
            old.Last = now;
            old.Text = text;
            old.Weight = Math.Min(8f, Math.Max(old.Weight, weight) + 0.2f);
            return;
        }

        comp.Memories.Add(new ResidentMemory
        {
            Time = now,
            Last = now,
            Id = id,
            Text = text,
            Subject = subject,
            Area = comp.Area,
            Weight = weight,
        });

        if (comp.Memories.Count <= MaxMemories)
            return;

        var worst = 0;
        var worstScore = float.MaxValue;
        for (var i = 0; i < comp.Memories.Count - 10; i++)
        {
            var memory = comp.Memories[i];
            var ageMinutes = (float) (now - memory.Last).TotalMinutes;
            var halfLife = memory.Weight >= 3f ? 240f : 30f;
            var score = memory.Weight * (1f + 0.1f * Math.Min(memory.Count, 10)) / (1f + ageMinutes / halfLife);
            if (score >= worstScore)
                continue;

            worstScore = score;
            worst = i;
        }

        comp.Memories.RemoveAt(worst);
    }

    public ResidentRelation Relate(ResidentComponent comp, EntityUid other)
    {
        if (comp.Relations.TryGetValue(other, out var relation))
            return relation;

        var now = _timing.CurTime;
        relation = new ResidentRelation
        {
            Name = NameOf(other),
            FirstMet = now,
            LastSeen = now,
        };
        comp.Relations[other] = relation;
        return relation;
    }

    private void OnAlertLevel(ref AlertLevelChangedEvent args)
    {
        var id = $"alert-{args.AlertLevel.Id.ToLowerInvariant()}";
        var query = EntityQueryEnumerator<ResidentComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!_mobState.IsAlive(uid))
                continue;

            comp.NextSpeech = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0.5f, 6f));
            Respond(uid, comp, id, null, id == "alert-red" || id == "alert-delta" || id == "alert-gamma" ? 0.3f : 0f, Stimulus.Alert);
        }
    }

    private void OnGravityChanged(ref GravityChangedEvent args)
    {
        var id = args.HasGravity ? "gravity-on" : "gravity-off";
        var query = EntityQueryEnumerator<ResidentComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.GridUid != args.ChangedGridIndex || !_mobState.IsAlive(uid))
                continue;

            Respond(uid, comp, id, null, args.HasGravity ? 0f : 0.2f, Stimulus.Noise);
        }
    }
}

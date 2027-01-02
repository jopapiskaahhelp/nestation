// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Server.Chat.Managers;
using Content.Server.Ghost.Roles.Components;
using Content.Shared._Nestation.Zombies;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Prying.Components;
using Content.Shared.SSDIndicator;
using Content.Shared.StatusEffectNew;
using Content.Shared.Weapons.Melee;
using Content.Shared.Zombies;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Nestation.Zombies;

/// <summary>
/// Drives zombie aging (frenzy, normal, decay) and the periodic mutations.
/// Works the same for NPC zombies and players that took them through a ghost role.
/// </summary>
public sealed partial class ZombieEvolutionSystem : SharedZombieEvolutionSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedStaminaSystem _stamina = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private StatusEffectsSystem _statusEffects = default!;
    [Dependency] private SharedJumpAbilitySystem _jump = default!;

    public static readonly TimeSpan FrenzyDuration = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan DecayAfter = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan FirstMutationDelay = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan MutationInterval = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan MutationDuration = TimeSpan.FromSeconds(6);

    private TimeSpan? _nextMutation;
    private TimeSpan _nextScheduleCheck;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<EntityZombifiedEvent>(OnZombified);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _nextMutation = null);
    }

    private void OnZombified(ref EntityZombifiedEvent args)
    {
        var stage = EnsureComp<ZombieStageComponent>(args.Target);
        stage.Stage = ZombieStage.Frenzy;
        stage.TurnedAt = _timing.CurTime;
        Dirty(args.Target, stage);

        _nextMutation ??= _timing.CurTime + FirstMutationDelay;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        UpdateStages(now);
        UpdateMutants(now);

        if (now < _nextScheduleCheck)
            return;

        _nextScheduleCheck = now + TimeSpan.FromSeconds(1);
        UpdateSchedule(now);
    }

    private void UpdateStages(TimeSpan now)
    {
        var query = EntityQueryEnumerator<ZombieStageComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            var age = now - comp.TurnedAt;
            var stage = age >= DecayAfter ? ZombieStage.Decay
                : age >= FrenzyDuration ? ZombieStage.Normal
                : ZombieStage.Frenzy;

            if (stage == comp.Stage)
                continue;

            comp.Stage = stage;
            Dirty(uid, comp);
            Movement.RefreshMovementSpeedModifiers(uid);

            var message = stage == ZombieStage.Decay ? "zombie-stage-decay" : "zombie-stage-normal";
            _popup.PopupEntity(Loc.GetString(message), uid, uid, PopupType.MediumCaution);
        }
    }

    private void UpdateSchedule(TimeSpan now)
    {
        if (_nextMutation is not { } next)
            return;

        var outbreak = false;
        var npcs = new List<EntityUid>();
        var players = new List<EntityUid>();

        var query = EntityQueryEnumerator<ZombieComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out _, out var state))
        {
            if (state.CurrentState == MobState.Dead)
                continue;

            outbreak = true;

            if (HasComp<ZombieMutantComponent>(uid) || !HasComp<HumanoidProfileComponent>(uid))
                continue;

            if (IsPlayerControlled(uid))
                players.Add(uid);
            else
                npcs.Add(uid);
        }

        if (!outbreak)
        {
            _nextMutation = null;
            return;
        }

        // A mutation that is due stays due until there is somebody to mutate.
        var candidates = npcs.Count > 0 ? npcs : players;
        if (now < next || candidates.Count == 0)
            return;

        _nextMutation = now + MutationInterval;
        StartMutation(_random.Pick(candidates));
    }

    // A disconnected player keeps the mind, a directly possessed body may only have the actor.
    private bool IsPlayerControlled(EntityUid uid)
    {
        return HasComp<ActorComponent>(uid) || TryComp<MindContainerComponent>(uid, out var mind) && mind.HasMind;
    }

    public void StartMutation(EntityUid uid)
    {
        if (!HasComp<ZombieComponent>(uid) || HasComp<ZombieMutantComponent>(uid))
            return;

        RemComp<ZombieStageComponent>(uid);

        // Nobody is coming back to an NPC body, so it must not doze off as a disconnected player would.
        if (!IsPlayerControlled(uid))
        {
            RemComp<SSDIndicatorComponent>(uid);
            _statusEffects.TryRemoveStatusEffect(uid, SSDIndicatorSystem.StatusEffectSSDSleeping);
        }

        var comp = AddComp<ZombieMutantComponent>(uid);
        comp.MutationStart = _timing.CurTime;
        comp.MutationEnd = _timing.CurTime + MutationDuration;
        Dirty(uid, comp);

        Heal(uid);
        _physics.SetLinearVelocity(uid, Vector2.Zero);
        Blocker.UpdateCanMove(uid);
        Movement.RefreshMovementSpeedModifiers(uid);

        _popup.PopupEntity(Loc.GetString("zombie-mutation-start", ("target", uid)), uid, PopupType.LargeCaution);
    }

    private void UpdateMutants(TimeSpan now)
    {
        var finished = new List<(EntityUid, ZombieMutantComponent)>();
        var aborted = new List<EntityUid>();

        var query = EntityQueryEnumerator<ZombieMutantComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var comp, out var state))
        {
            var dead = state.CurrentState == MobState.Dead;

            if (comp.Mutating)
            {
                if (dead)
                    aborted.Add(uid);
                else if (now >= comp.MutationEnd)
                    finished.Add((uid, comp));

                continue;
            }

            if (dead || now < comp.NextRoar)
                continue;

            comp.NextRoar = now + comp.RoarInterval;
            Roar(uid, comp);
        }

        foreach (var (uid, comp) in finished)
        {
            FinishMutation(uid, comp);
        }

        foreach (var uid in aborted)
        {
            // Killed halfway through: pick someone else right away.
            RemComp<ZombieMutantComponent>(uid);
            Blocker.UpdateCanMove(uid);
            Movement.RefreshMovementSpeedModifiers(uid);
            _nextMutation = now;
        }
    }

    private void FinishMutation(EntityUid uid, ZombieMutantComponent comp)
    {
        comp.Mutating = false;
        comp.NextRoar = _timing.CurTime + comp.RoarInterval;
        Dirty(uid, comp);

        Heal(uid);

        // Dead first, so the thresholds never end up out of order.
        _thresholds.SetMobStateThreshold(uid, comp.DeadThreshold, MobState.Dead);
        _thresholds.SetMobStateThreshold(uid, comp.CriticalThreshold, MobState.Critical);

        if (TryComp<MeleeWeaponComponent>(uid, out var melee))
        {
            melee.Damage = new(comp.Damage);
            melee.AttackRate = comp.AttackRate;
            melee.Range = comp.AttackRange;
            Dirty(uid, melee);
        }

        if (TryComp<FixturesComponent>(uid, out var fixtures) && fixtures.Fixtures.TryGetValue("fix1", out var fixture))
        {
            _physics.SetRadius(uid, "fix1", fixture, fixture.Shape, comp.BodyRadius, fixtures);
            _physics.SetDensity(uid, "fix1", fixture, comp.BodyDensity, manager: fixtures);
        }

        if (TryComp<StaminaComponent>(uid, out var stamina))
        {
            stamina.BaseCritThreshold = comp.StaminaThreshold;
            _stamina.RefreshStaminaCritThreshold((uid, stamina));
            Dirty(uid, stamina);
        }

        if (TryComp<PryingComponent>(uid, out var prying))
        {
            prying.SpeedModifier = 1.5f;
            Dirty(uid, prying);
        }

        // The action stays on the body, so a later ghost role player gets it too.
        _jump.SetJumpAbility(uid, comp.LeapAction, comp.LeapDistance);

        if (TryComp<GhostRoleComponent>(uid, out var ghostRole))
        {
            ghostRole.RoleName = Loc.GetString("zombie-mutant-name");
            ghostRole.RoleDescription = Loc.GetString("zombie-mutant-desc");
        }

        Blocker.UpdateCanMove(uid);
        Movement.RefreshMovementSpeedModifiers(uid);

        if (_player.TryGetSessionByEntity(uid, out var session))
            _chat.DispatchServerMessage(session, Loc.GetString("zombie-mutation-greeting"));
    }

    private void Heal(EntityUid uid)
    {
        _damageable.ClearAllDamage(uid);
        _mobState.ChangeMobState(uid, MobState.Alive);
    }

    public List<string> GetRoars(string folder)
    {
        var roars = _resources.ContentFindFiles(folder)
            .Select(path => path.ToString())
            .Where(IsSound)
            .ToList();

        // Packaged servers ship no audio files, only their metadata prototypes.
        if (roars.Count == 0)
        {
            roars = _proto.EnumeratePrototypes<AudioMetadataPrototype>()
                .Select(audio => audio.ID)
                .Where(id => id.StartsWith(folder) && IsSound(id))
                .ToList();
        }

        return roars;
    }

    private static bool IsSound(string path)
    {
        return path.EndsWith(".ogg") || path.EndsWith(".wav");
    }

    private void Roar(EntityUid uid, ZombieMutantComponent comp)
    {
        var roars = GetRoars(comp.RoarFolder);
        if (roars.Count == 0)
            return;

        var sound = new SoundPathSpecifier(new ResPath(_random.Pick(roars)),
            AudioParams.Default.WithVolume(4f).WithMaxDistance(25f));
        _audio.PlayPvs(sound, uid);
    }
}

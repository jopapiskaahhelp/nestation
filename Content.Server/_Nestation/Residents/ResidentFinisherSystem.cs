// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.Fluids.EntitySystems;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Shared._Nestation.Residents;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Zombies;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentFinisherSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private PuddleSystem _puddle = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private NPCSteeringSystem _steering = default!;

    private const float MaxLockSeconds = 6f;
    private const float ZombieCooldown = 6f;
    private const float VictimCooldown = 20f;

    private static readonly ProtoId<ReagentPrototype> BloodId = "Blood";
    private static readonly ProtoId<DamageTypePrototype> SlashId = "Slash";

    private static readonly SoundSpecifier[] BiteSounds =
    {
        new SoundPathSpecifier("/Audio/Effects/bite.ogg"),
        new SoundPathSpecifier("/Audio/Effects/gib1.ogg"),
        new SoundPathSpecifier("/Audio/Effects/gib2.ogg"),
        new SoundPathSpecifier("/Audio/Effects/gib3.ogg"),
    };

    private static readonly SoundSpecifier ThudSound = new SoundPathSpecifier("/Audio/Effects/hit_kick.ogg");
    private static readonly SoundSpecifier SplatSound = new SoundPathSpecifier("/Audio/Effects/Fluids/splat.ogg");

    private enum StepResult : byte
    {
        Continue,
        Finish,
        Abort,
    }

    private sealed class Script
    {
        public EntityUid Zombie;
        public EntityUid Victim;
        public ResidentFinisherKind Kind;
        public ResidentFinisherTiming Timing;
        public TimeSpan Start;
        public Vector2 ZombieStart;
        public Vector2 ZombieMeet;
        public Vector2 VictimStart;
        public Vector2 VictimTarget;
        public Vector2 Dir;
        public float NextBite;
        public bool Impacted;
        public bool Slumped;
    }

    private readonly Dictionary<EntityUid, Script> _scripts = new();
    private readonly Dictionary<EntityUid, TimeSpan> _cooldown = new();
    private readonly List<EntityUid> _keys = new();
    private readonly List<EntityUid> _expired = new();
    private TimeSpan _nextPrune;
    private readonly Dictionary<EntityUid, Dictionary<EntityUid, TimeSpan>> _hits = new();
    private readonly List<Action> _deferred = new();
    private readonly HashSet<EntityUid> _pending = new();
    private readonly List<Action> _batch = new();

    private bool Busy(EntityUid uid)
    {
        return _pending.Contains(uid) || HasComp<ResidentFinisherComponent>(uid);
    }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DamageableComponent, BeforeDamageChangedEvent>(OnBeforeDamage);
        SubscribeLocalEvent<ResidentFinisherComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<ResidentFinisherComponent> ent, ref ComponentStartup args)
    {
        if (ent.Comp.Until == TimeSpan.Zero)
            RemCompDeferred<ResidentFinisherComponent>(ent.Owner);
    }

    private void OnBeforeDamage(Entity<DamageableComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled)
            return;

        if (_pending.Contains(ent.Owner))
        {
            args.Cancelled = true;
            return;
        }

        if (TryComp<ResidentFinisherComponent>(ent.Owner, out var locked) && locked.Invulnerable)
        {
            args.Cancelled = true;
            return;
        }

        if (args.Origin is not { } zombie || !HasComp<ResidentZombieComponent>(zombie))
            return;

        var incoming = args.Damage.GetTotal();
        if (incoming <= FixedPoint2.Zero)
            return;

        RecordHit(zombie, ent.Owner);

        var projected = _damageable.GetTotalDamage(new Entity<DamageableComponent?>(ent.Owner, ent.Comp)) + incoming;
        if (TryBeginFeast(ent.Owner, projected))
        {
            args.Cancelled = true;
            return;
        }

        if (!CanFinish(zombie, ent.Owner, projected))
            return;

        if (Begin(zombie, ent.Owner))
            args.Cancelled = true;
    }

    private bool CanFinish(EntityUid zombie, EntityUid victim, FixedPoint2 projected)
    {
        var now = _timing.CurTime;

        if (zombie == victim || Busy(zombie) || Busy(victim))
            return false;

        if (_cooldown.TryGetValue(zombie, out var zombieUntil) && zombieUntil > now)
            return false;

        if (_cooldown.TryGetValue(victim, out var victimUntil) && victimUntil > now)
            return false;

        if (!HasComp<HumanoidProfileComponent>(victim) || HasComp<ZombieComponent>(victim) || HasComp<ZombieImmuneComponent>(victim))
            return false;

        if (!_mobState.IsAlive(victim) || !_mobState.IsAlive(zombie))
            return false;

        if (!_thresholds.TryGetThresholdForState(victim, MobState.Critical, out var crit) || projected < crit.Value)
            return false;

        if (_container.IsEntityInContainer(zombie) || _container.IsEntityInContainer(victim))
            return false;

        var zombieXform = Transform(zombie);
        var victimXform = Transform(victim);
        if (zombieXform.MapID != victimXform.MapID || zombieXform.MapID == MapId.Nullspace)
            return false;

        var distance = (_transform.GetWorldPosition(victimXform) - _transform.GetWorldPosition(zombieXform)).Length();
        return distance <= 3.2f && _examine.InRangeUnOccluded(zombie, victim, 3.5f);
    }

    private bool Begin(EntityUid zombie, EntityUid victim)
    {
        _pending.Add(zombie);
        _pending.Add(victim);

        _deferred.Add(() =>
        {
            _pending.Remove(zombie);
            _pending.Remove(victim);

            if (!Exists(zombie) || !Exists(victim) || !_mobState.IsAlive(zombie) || !_mobState.IsAlive(victim)
                || Transform(zombie).MapID != Transform(victim).MapID)
                return;

            CommitBegin(zombie, victim);
        });

        return true;
    }

    private void CommitBegin(EntityUid zombie, EntityUid victim)
    {
        var now = _timing.CurTime;
        var kind = (ResidentFinisherKind) _random.Next(3);
        var timing = ResidentFinisherTimings.Get(kind);

        var zombiePos = _transform.GetWorldPosition(zombie);
        var victimPos = _transform.GetWorldPosition(victim);
        var delta = victimPos - zombiePos;
        var distance = delta.Length();
        var dir = distance > 0.05f ? delta / distance : _random.NextAngle().ToVec();

        var meet = distance > timing.Gap ? victimPos - dir * timing.Gap : zombiePos;
        var victimTarget = kind == ResidentFinisherKind.Neck ? meet + dir * timing.PullGap : victimPos;

        var until = now + TimeSpan.FromSeconds(MathF.Min(timing.End + 1f, MaxLockSeconds));
        AddComp(zombie, new ResidentFinisherComponent { Partner = victim, Until = until });
        AddComp(victim, new ResidentFinisherComponent { Partner = zombie, Until = until });

        RemComp<NPCMeleeCombatComponent>(zombie);
        _steering.Unregister(zombie);
        _steering.Unregister(victim);
        _stun.TryAddStunDuration(victim, TimeSpan.FromSeconds(timing.End + 0.5f));

        _transform.SetWorldRotation(zombie, dir.ToWorldAngle());
        _transform.SetWorldRotation(victim, (-dir).ToWorldAngle());

        _scripts[zombie] = new Script
        {
            Zombie = zombie,
            Victim = victim,
            Kind = kind,
            Timing = timing,
            Start = now,
            ZombieStart = zombiePos,
            ZombieMeet = meet,
            VictimStart = victimPos,
            VictimTarget = victimTarget,
            Dir = dir,
            NextBite = kind == ResidentFinisherKind.Pounce ? timing.Reach : timing.Event,
        };

        RaiseNetworkEvent(new ResidentFinisherEvent(GetNetEntity(zombie), GetNetEntity(victim), kind), Filter.Pvs(zombie, entityManager: EntityManager));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        if (_deferred.Count > 0)
        {
            _batch.Clear();
            _batch.AddRange(_deferred);
            _deferred.Clear();

            foreach (var action in _batch)
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    Log.Error($"Resident finisher deferred start failed: {e}");
                }
            }

            _batch.Clear();
        }

        _expired.Clear();
        var locks = EntityQueryEnumerator<ResidentFinisherComponent>();
        while (locks.MoveNext(out var uid, out var comp))
        {
            if (now >= comp.Until)
                _expired.Add(uid);
        }

        foreach (var uid in _expired)
            RemComp<ResidentFinisherComponent>(uid);

        if (now >= _nextPrune)
        {
            _nextPrune = now + TimeSpan.FromSeconds(30);
            _expired.Clear();
            foreach (var (uid, until) in _cooldown)
            {
                if (until < now)
                    _expired.Add(uid);
            }

            foreach (var uid in _expired)
                _cooldown.Remove(uid);

            PruneHits(now);
        }

        UpdateFeast(now);

        if (_scripts.Count == 0)
            return;

        _keys.Clear();
        _keys.AddRange(_scripts.Keys);
        foreach (var key in _keys)
        {
            if (!_scripts.TryGetValue(key, out var script))
                continue;

            var result = StepResult.Abort;
            try
            {
                result = Step(script, now);
            }
            catch (Exception e)
            {
                Log.Error($"Resident finisher failed: {e}");
            }

            if (result != StepResult.Continue)
                End(script, now, result == StepResult.Finish);
        }
    }

    private static float Ease(float p)
    {
        p = Math.Clamp(p, 0f, 1f);
        return p * p * (3f - 2f * p);
    }

    private void Place(EntityUid uid, Vector2 pos)
    {
        var xform = Transform(uid);
        if ((_transform.GetWorldPosition(xform) - pos).LengthSquared() < 0.0025f)
            return;

        _transform.SetWorldPosition(new Entity<TransformComponent>(uid, xform), pos);
    }

    private StepResult Step(Script s, TimeSpan now)
    {
        if (!Exists(s.Zombie) || !Exists(s.Victim)
            || !HasComp<ResidentFinisherComponent>(s.Zombie) || !HasComp<ResidentFinisherComponent>(s.Victim)
            || !_mobState.IsAlive(s.Zombie) || !_mobState.IsAlive(s.Victim)
            || Transform(s.Zombie).MapID != Transform(s.Victim).MapID)
            return StepResult.Abort;

        var elapsed = (float) (now - s.Start).TotalSeconds;
        var t = s.Timing;

        if (elapsed < t.Reach)
            Place(s.Zombie, Vector2.Lerp(s.ZombieStart, s.ZombieMeet, Ease(elapsed / t.Reach)));
        else
            Place(s.Zombie, s.ZombieMeet);

        if (s.Kind == ResidentFinisherKind.Neck)
        {
            if (elapsed < t.Reach)
                Place(s.Victim, s.VictimStart);
            else if (elapsed < t.Event)
                Place(s.Victim, Vector2.Lerp(s.VictimStart, s.VictimTarget, Ease((elapsed - t.Reach) / (t.Event - t.Reach))));
            else
                Place(s.Victim, s.VictimTarget);
        }
        else
        {
            Place(s.Victim, s.VictimStart);
        }

        var impactAt = s.Kind == ResidentFinisherKind.Slam ? t.Event : t.Reach;
        if (s.Kind != ResidentFinisherKind.Neck && !s.Impacted && elapsed >= impactAt)
        {
            s.Impacted = true;
            _standing.Down(s.Victim, true, true, true);
            _audio.PlayPvs(ThudSound, s.Victim);
            _audio.PlayPvs(SplatSound, s.Victim);
            for (var i = 0; i < 4; i++)
                Spill(s.Victim, t.Spray, _random.NextFloat(4f, 8f));
        }

        if (s.Kind == ResidentFinisherKind.Neck && !s.Slumped && elapsed >= t.End - 0.25f)
        {
            s.Slumped = true;
            _standing.Down(s.Victim, true, true, true);
        }

        while (elapsed >= s.NextBite && s.NextBite <= t.End - 0.3f)
        {
            Bite(s);
            s.NextBite += t.Bite;
        }

        return elapsed >= t.End ? StepResult.Finish : StepResult.Continue;
    }

    private void Bite(Script s)
    {
        _audio.PlayPvs(_random.Pick(BiteSounds), s.Victim);

        var puddles = _random.Next(1, 3);
        for (var i = 0; i < puddles; i++)
            Spill(s.Victim, s.Timing.Spray, _random.NextFloat(3f, 6f));
    }

    private void Spill(EntityUid anchor, float radius, float amount)
    {
        var xform = Transform(anchor);
        var center = _transform.GetWorldPosition(xform);
        var angle = _random.NextFloat(0f, MathF.PI * 2f);
        var pos = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * _random.NextFloat(0.2f, radius);

        if (!_maps.TryFindGridAt(xform.MapID, pos, out var gridUid, out var grid))
            return;

        var coords = new EntityCoordinates(gridUid, _maps.WorldToLocal(gridUid, grid, pos));
        _puddle.TrySpillAt(coords, new Solution(BloodId, FixedPoint2.New(amount)), out _, false);
    }

    private void End(Script s, TimeSpan now, bool finish)
    {
        _scripts.Remove(s.Zombie);

        if (Exists(s.Zombie))
            RemComp<ResidentFinisherComponent>(s.Zombie);

        if (Exists(s.Victim))
            RemComp<ResidentFinisherComponent>(s.Victim);

        _cooldown[s.Zombie] = now + TimeSpan.FromSeconds(ZombieCooldown);
        _cooldown[s.Victim] = now + TimeSpan.FromSeconds(VictimCooldown);

        if (Exists(s.Zombie))
        {
            if (TryComp<ResidentComponent>(s.Zombie, out var resident))
            {
                resident.PreyIgnore[s.Victim] = now + TimeSpan.FromSeconds(90);
                resident.RoamTarget = null;
            }

            if (TryComp<ResidentZombieComponent>(s.Zombie, out var z))
            {
                if (z.Prey == s.Victim)
                    z.Prey = null;

                z.LastKnown = null;
                z.Noise = null;
            }
        }

        if (finish)
            ForceCrit(s.Victim, Exists(s.Zombie) ? s.Zombie : null);
    }

    private void ForceCrit(EntityUid victim, EntityUid? origin)
    {
        if (!Exists(victim) || !_mobState.IsAlive(victim))
            return;

        if (!_thresholds.TryGetThresholdForState(victim, MobState.Critical, out var crit) || !TryComp<DamageableComponent>(victim, out var damageable))
            return;

        var need = crit.Value - _damageable.GetTotalDamage(new Entity<DamageableComponent?>(victim, damageable)) + FixedPoint2.New(1);
        if (need > FixedPoint2.Zero)
        {
            var spec = new DamageSpecifier();
            spec.DamageDict[SlashId] = need > FixedPoint2.New(300) ? FixedPoint2.New(300) : need;
            _damageable.ChangeDamage(victim, spec, ignoreResistances: true, interruptsDoAfters: true, origin: origin, ignoreGlobalModifiers: true);
        }

        _standing.Down(victim, false, true, true);
    }
}

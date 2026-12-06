// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server._Nestation.Unbalanced;
using Content.Shared.Camera;
using Content.Shared.Climbing.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.Firefight;

public sealed partial class FirefightSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    private static readonly SoundPathSpecifier SandbagHitSound = new("/Audio/Weapons/smash.ogg");
    private readonly Dictionary<EntityUid, TimeSpan> _lastBraceNotice = new();
    private readonly Dictionary<EntityUid, TimeSpan> _lastSandbagNotice = new();

    private const float MoveDeadzone = 0.4f;
    private const float MoveDegreesPerSpeed = 1.6f;
    private const float MoveDegreesMax = 8f;

    private const float StillSpeed = 0.35f;
    private const float SteadyAfter = 1f;
    private const float StillTimeCap = 10f;
    private const float SteadyMultiplier = 0.6f;
    private const float BracedCoverMultiplier = 0.55f;
    private const float ProneMultiplier = 0.65f;

    private const float SuppressionPerBullet = 0.14f;
    private const float SuppressionCooldown = 0.08f;
    private const float SuppressionDecay = 0.3f;
    private const float SuppressionDegrees = 6f;
    private const float SuppressionBreaksSteady = 0.5f;
    private const float SuppressionNoticeAt = 0.5f;
    private const float SuppressionNoticeCooldown = 10f;
    private const float SuppressionKick = 0.07f;

    private const float FlinchMinDamage = 5f;
    private const float FlinchDamageScale = 40f;
    private const float FlinchMin = 0.2f;
    private const float FlinchMax = 0.7f;
    private const float FlinchDecay = 0.8f;
    private const float FlinchDegrees = 7f;
    private const float FlinchKickBase = 0.12f;
    private const float FlinchKickScale = 0.2f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<FlyBySoundComponent, StartCollideEvent>(OnFlyBy);
        SubscribeLocalEvent<HandsComponent, DamageDealtEvent>(OnDamageDealt);
        SubscribeLocalEvent<HandsComponent, BeforeDamageChangedEvent>(OnBeforeBulletDamage);
    }

    private void OnBeforeBulletDamage(Entity<HandsComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || args.Origin is not { } origin || !Exists(origin) || origin == ent.Owner)
            return;

        if (!_mobState.IsAlive(ent.Owner))
            return;

        // Directional Sandbag / Barricade Cover Absorption (~42% of frontal bullets hit the sandbag instead of the soldier!)
        if (!args.Damage.DamageDict.TryGetValue("Piercing", out var pierce) || pierce <= FixedPoint2.Zero)
            return;

        var xform = Transform(ent.Owner);
        if (xform.MapID == MapId.Nullspace)
            return;

        var originXform = Transform(origin);
        if (originXform.MapID != xform.MapID)
            return;

        var victimPos = _transform.GetWorldPosition(xform);
        var shooterPos = _transform.GetWorldPosition(originXform);
        var toShooter = shooterPos - victimPos;
        var shooterDist = toShooter.Length();
        if (shooterDist < 1.8f)
            return;

        var dirToShooter = toShooter / shooterDist;
        var coords = new MapCoordinates(victimPos, xform.MapID);

        foreach (var (coverUid, _) in _lookup.GetEntitiesInRange<ClimbableComponent>(coords, 1.35f, LookupFlags.Static))
        {
            var protoId = MetaData(coverUid).EntityPrototype?.ID;
            if (protoId == null || (!protoId.Contains("Barricade", StringComparison.OrdinalIgnoreCase) && !protoId.Contains("Sandbag", StringComparison.OrdinalIgnoreCase)))
                continue;

            var coverPos = _transform.GetWorldPosition(coverUid);
            var toCover = coverPos - victimPos;
            var coverDist = toCover.Length();
            if (coverDist < 0.2f || coverDist > 1.35f)
                continue;

            // Sandbag must actually sit BETWEEN the victim and the shooter (flanking bypasses it!)
            if (Vector2.Dot(toCover / coverDist, dirToShooter) < 0.35f)
                continue;

            if (_random.Prob(0.42f))
            {
                args.Cancelled = true;
                _audio.PlayPvs(SandbagHitSound, coverUid, AudioParams.Default.WithVolume(-6f));

                if (TryComp<DamageableComponent>(coverUid, out var coverDmg))
                {
                    var chip = new DamageSpecifier();
                    chip.DamageDict["Structural"] = FixedPoint2.New(12f);
                    _damageable.TryChangeDamage((coverUid, coverDmg), chip, ignoreResistances: true, interruptsDoAfters: false);
                }

                if (HasComp<ActorComponent>(ent.Owner))
                {
                    var now = _timing.CurTime;
                    if (!_lastSandbagNotice.TryGetValue(ent.Owner, out var last) || (now - last).TotalSeconds > 6.0)
                    {
                        _lastSandbagNotice[ent.Owner] = now;
                        _popup.PopupEntity("Мешки приняли пулю!", ent.Owner, ent.Owner);
                    }
                }

                return;
            }

            break;
        }
    }

    private void OnFlyBy(Entity<FlyBySoundComponent> ent, ref StartCollideEvent args)
    {
        if (args.OurFixtureId != SharedFlyBySoundSystem.FlyByFixture)
            return;

        var target = args.OtherEntity;

        if (!HasComp<HandsComponent>(target) ||
            HasComp<UnbalancedComponent>(target) ||
            !_mobState.IsAlive(target))
        {
            return;
        }

        if (TryComp<ProjectileComponent>(ent, out var projectile) && projectile.Shooter == target)
            return;

        var comp = EnsureState(target);
        var now = _timing.CurTime;

        if (now - comp.LastSuppressed < TimeSpan.FromSeconds(SuppressionCooldown))
            return;

        comp.LastSuppressed = now;
        comp.Suppression = MathF.Min(1f, comp.Suppression + SuppressionPerBullet);

        if (!HasComp<ActorComponent>(target))
            return;

        _recoil.KickCamera(target, _random.NextAngle().ToVec() * SuppressionKick);

        if (comp.Suppression >= SuppressionNoticeAt &&
            now - comp.LastNotice > TimeSpan.FromSeconds(SuppressionNoticeCooldown))
        {
            comp.LastNotice = now;
            _popup.PopupEntity(Loc.GetString("firefight-suppressed"), target, target);
        }
    }

    private void OnDamageDealt(Entity<HandsComponent> ent, ref DamageDealtEvent args)
    {
        if (HasComp<UnbalancedComponent>(ent) || !_mobState.IsAlive(ent))
            return;

        var total = args.Damage.GetTotal().Float();

        if (total < FlinchMinDamage)
            return;

        var comp = EnsureState(ent);
        comp.Flinch = MathF.Min(1f, comp.Flinch + Math.Clamp(total / FlinchDamageScale, FlinchMin, FlinchMax));

        if (HasComp<ActorComponent>(ent))
            _recoil.KickCamera(ent, _random.NextAngle().ToVec() * (FlinchKickBase + comp.Flinch * FlinchKickScale));
    }

    public Angle ModifyCone(EntityUid user, Angle cone)
    {
        if (!HasComp<HandsComponent>(user) || HasComp<UnbalancedComponent>(user))
            return cone;

        var comp = EnsureState(user);
        var speed = TryComp<PhysicsComponent>(user, out var body) ? body.LinearVelocity.Length() : 0f;

        var addDegrees = comp.Suppression * SuppressionDegrees + comp.Flinch * FlinchDegrees;

        if (speed > MoveDeadzone)
            addDegrees += MathF.Min((speed - MoveDeadzone) * MoveDegreesPerSpeed, MoveDegreesMax);

        var multiplier = 1f;

        if (speed <= StillSpeed &&
            comp.StillTime >= SteadyAfter &&
            comp.Suppression < SuppressionBreaksSteady)
        {
            multiplier *= SteadyMultiplier;
        }

        // Weapon Cover Bracing: resting rifle/LMG on adjacent sandbag/barricade/table cuts spread sharply!
        if (speed <= StillSpeed && IsAdjacentToBracingCover(user))
        {
            multiplier *= BracedCoverMultiplier;
            if (HasComp<ActorComponent>(user))
            {
                var now = _timing.CurTime;
                if (!_lastBraceNotice.TryGetValue(user, out var last) || (now - last).TotalSeconds > 18.0)
                {
                    _lastBraceNotice[user] = now;
                    _popup.PopupEntity("Упор на баррикаду — огонь стабилизирован", user, user);
                }
            }
        }

        if (_standing.IsDown(user))
            multiplier *= ProneMultiplier;

        return new Angle(Math.Max(0d, cone.Theta * multiplier + Angle.FromDegrees(addDegrees).Theta));
    }

    private bool IsAdjacentToBracingCover(EntityUid user)
    {
        var xform = Transform(user);
        if (xform.MapID == MapId.Nullspace)
            return false;

        var coords = new MapCoordinates(_transform.GetWorldPosition(xform), xform.MapID);
        foreach (var _ in _lookup.GetEntitiesInRange<ClimbableComponent>(coords, 1.35f, LookupFlags.Static))
            return true;

        return false;
    }

    private FirefightComponent EnsureState(EntityUid uid)
    {
        if (TryComp(uid, out FirefightComponent? comp))
            return comp;

        comp = AddComp<FirefightComponent>(uid);
        comp.StillTime = SteadyAfter;
        return comp;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<FirefightComponent, PhysicsComponent>();

        while (query.MoveNext(out _, out var comp, out var body))
        {
            if (body.LinearVelocity.Length() > StillSpeed)
                comp.StillTime = 0f;
            else
                comp.StillTime = MathF.Min(comp.StillTime + frameTime, StillTimeCap);

            if (comp.Suppression > 0f)
                comp.Suppression = MathF.Max(0f, comp.Suppression - SuppressionDecay * frameTime);

            if (comp.Flinch > 0f)
                comp.Flinch = MathF.Max(0f, comp.Flinch - FlinchDecay * frameTime);
        }
    }
}

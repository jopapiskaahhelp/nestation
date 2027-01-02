// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.Chat.Managers;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Popups;
using Content.Shared.SSDIndicator;
using Content.Shared._Nestation.Pain;
using Content.Shared._Nestation.UndergroundWars;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwKingSystem : EntitySystem
{
    private const float Arrive = 0.35f;

    [Dependency] private UwSoundSystem _sound = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private UwRoundSystem _round = default!;
    [Dependency] private UwTeamSystem _team = default!;

    private readonly Dictionary<EntityUid, EntityUid?> _streams = new();

    public override void Initialize()
    {
        base.Initialize();
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
        SubscribeLocalEvent<UwKingComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<UwKingComponent, BeforeDamageChangedEvent>(OnBeforeDamage);
        SubscribeLocalEvent<UwKingComponent, MobStateChangedEvent>(OnMobState);
        SubscribeLocalEvent<UwKingDoorComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<UwKingDoorComponent, UwKingDoorDoAfterEvent>(OnBombed);
    }

    private void OnMapInit(Entity<UwKingComponent> ent, ref MapInitEvent args)
    {
        RemCompDeferred<PainComponent>(ent);
        RemCompDeferred<SlowOnDamageComponent>(ent);
        RemCompDeferred<SSDIndicatorComponent>(ent);
        RemCompDeferred<SatiationComponent>(ent);
        RemCompDeferred<SatiationDamageComponent>(ent);
        RemCompDeferred<SatiationSpeedModifierComponent>(ent);
        RemCompDeferred<SatiationCounterAlertComponent>(ent);
    }

    private void OnBeforeDamage(Entity<UwKingComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (!ent.Comp.Exposed || args.Origin is { } origin && _team.GetTeam(origin) == UwTeam.Deep)
            args.Cancelled = true;
    }

    private void OnMobState(Entity<UwKingComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || ent.Comp.Done)
            return;

        ent.Comp.Done = true;
        _sound.Global("king_death");
        _round.Finish("uw-outro-king-dead-1", "uw-outro-king-dead-2");
    }

    private void OnActivate(Entity<UwKingDoorComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        var user = args.User;

        if (!CanBomb(user))
        {
            _popup.PopupEntity(Loc.GetString("uw-door-not-ready"), ent, user);
            return;
        }

        if (ent.Comp.Worker is { } worker && _doAfter.IsRunning(ent.Comp.WorkId))
        {
            _popup.PopupEntity(Loc.GetString("uw-gate-busy"), ent, user);
            return;
        }

        var doArgs = new DoAfterArgs(EntityManager, user, ent.Comp.BombTime, new UwKingDoorDoAfterEvent(), ent, ent)
        {
            BreakOnMove = false,
            NeedHand = false,
            RequireCanInteract = true,
            DistanceThreshold = ent.Comp.Range,
        };

        if (!_doAfter.TryStartDoAfter(doArgs, out var id))
            return;

        ent.Comp.Worker = user;
        ent.Comp.WorkId = id;
        _popup.PopupEntity(Loc.GetString("uw-gate-start"), ent, user);
        _streams[ent] = _sound.At("bomb_door", ent, 30f);
        _chat.DispatchServerAnnouncement(Loc.GetString("uw-door-planting"));
    }

    private bool CanBomb(EntityUid user)
    {
        return _round.Phase == UwPhase.Siege
               && _round.Stage == UwStage.Throne
               && _round.Step == 2
               && _team.GetTeam(user) == UwTeam.Surface;
    }

    private void OnBombed(Entity<UwKingDoorComponent> ent, ref UwKingDoorDoAfterEvent args)
    {
        ent.Comp.Worker = null;
        ent.Comp.WorkId = null;
        _sound.Stop(_streams, ent);

        if (args.Cancelled || args.Handled || !CanBomb(args.User))
            return;

        args.Handled = true;
        _explosion.QueueExplosion(_transform.GetMapCoordinates(ent), "Default", 30f, 4f, 8f, ent, canCreateVacuum: false);

        var doors = EntityQueryEnumerator<UwKingDoorComponent>();
        while (doors.MoveNext(out var door, out _))
        {
            QueueDel(door);
        }

        var kings = EntityQueryEnumerator<UwKingComponent>();
        while (kings.MoveNext(out _, out var king))
        {
            king.Exposed = true;
        }

        _round.ExposeKing();
        _sound.Spot("gate_breach", Transform(ent).Coordinates, 40f);
        _sound.Global("king_alarm");
        _chat.DispatchServerAnnouncement(Loc.GetString("uw-door-breached"));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<UwKingComponent, InputMoverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var king, out var mover, out var xform))
        {
            if (!king.Exposed || king.Done)
                continue;

            king.MoveDir = Vector2.Zero;
            if (_round.Phase == UwPhase.Siege && _mobState.IsAlive(uid))
                Steer(uid, king, xform);

            Walk(uid, king, mover);
        }
    }

    private void Steer(EntityUid uid, UwKingComponent king, TransformComponent xform)
    {
        var path = new List<(int Order, Vector2 Position)>();
        var query = EntityQueryEnumerator<UwKingPathComponent, TransformComponent>();
        while (query.MoveNext(out var marker, out var point, out var at))
        {
            if (at.GridUid == xform.GridUid)
                path.Add((point.Order, _transform.GetWorldPosition(marker)));
        }

        if (path.Count == 0)
            return;

        path.Sort((a, b) => a.Order.CompareTo(b.Order));

        var position = _transform.GetWorldPosition(xform);
        while (king.Index < path.Count && (path[king.Index].Position - position).Length() <= Arrive)
        {
            king.Index++;
        }

        if (king.Index >= path.Count)
        {
            king.Done = true;
            QueueDel(uid);
            _round.Finish("uw-outro-king-evac", "uw-outro-king-held", "uw-outro-king-peace");
            return;
        }

        king.MoveDir = Vector2.Normalize(path[king.Index].Position - position);
    }

    private void Walk(EntityUid uid, UwKingComponent king, InputMoverComponent mover)
    {
        var input = king.MoveDir;
        if (input != Vector2.Zero)
            input = (-_mover.GetParentGridAngle(mover)).RotateVec(input);

        mover.CurTickWalkMovement = input;
        mover.CurTickSprintMovement = Vector2.Zero;
        mover.LastInputTick = _timing.CurTick;
        mover.LastInputSubTick = ushort.MaxValue;

        var moving = king.MoveDir != Vector2.Zero;
        if (moving == king.WasMoving)
            return;

        king.WasMoving = moving;
        var ev = new SpriteMoveEvent(moving);
        RaiseLocalEvent(uid, ref ev);
    }
}

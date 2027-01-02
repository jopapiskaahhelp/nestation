// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwFlagSystem : EntitySystem
{
    [Dependency] private UwSoundSystem _sound = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private UwTeamSystem _team = default!;

    private readonly Dictionary<EntityUid, EntityUid?> _streams = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<UwFlagComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<UwFlagComponent, UwFlagDoAfterEvent>(OnDoAfter);
    }

    private void OnActivate(Entity<UwFlagComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        var user = args.User;
        var flag = ent.Comp;

        if (flag.Locked)
        {
            _popup.PopupEntity(Loc.GetString("uw-flag-locked"), ent, user);
            return;
        }

        if (flag.State is UwFlagState.Raising or UwFlagState.Lowering)
        {
            _popup.PopupEntity(Loc.GetString("uw-flag-busy"), ent, user);
            return;
        }

        var team = _team.GetTeam(user);
        if (team == UwTeam.None)
        {
            _popup.PopupEntity(Loc.GetString("uw-flag-no-kpd"), ent, user);
            return;
        }

        UwFlagState next;
        if (flag.State == UwFlagState.Raised)
        {
            if (flag.OwnerTeam == team)
            {
                _popup.PopupEntity(Loc.GetString("uw-flag-already-yours"), ent, user);
                return;
            }

            next = UwFlagState.Lowering;
        }
        else
        {
            next = UwFlagState.Raising;
        }

        var doArgs = new DoAfterArgs(EntityManager, user, flag.Duration, new UwFlagDoAfterEvent(), ent, ent)
        {
            BreakOnMove = false,
            NeedHand = false,
            RequireCanInteract = true,
            DistanceThreshold = flag.Range,
        };

        if (!_doAfter.TryStartDoAfter(doArgs, out var id))
            return;

        var now = _timing.CurTime;
        flag.Worker = user;
        flag.WorkId = id;
        flag.Actor = team;
        flag.State = next;
        flag.StateStart = now;
        flag.StateEnd = now + TimeSpan.FromSeconds(flag.Duration);
        Dirty(ent);

        var key = next == UwFlagState.Raising ? "uw-flag-start-raise" : "uw-flag-start-lower";
        _popup.PopupEntity(Loc.GetString(key), ent, user);
        _streams[ent] = _sound.At("flag_crank", ent);
    }

    private void OnDoAfter(Entity<UwFlagComponent> ent, ref UwFlagDoAfterEvent args)
    {
        var flag = ent.Comp;

        if (flag.Worker != args.User)
            return;

        flag.Worker = null;
        flag.WorkId = null;
        _sound.Stop(_streams, ent);

        if (args.Cancelled || flag.Locked)
        {
            flag.State = flag.State == UwFlagState.Raising ? UwFlagState.Down : UwFlagState.Raised;
            Dirty(ent);
            return;
        }

        if (flag.State == UwFlagState.Raising)
        {
            flag.OwnerTeam = flag.Actor;
            flag.State = UwFlagState.Raised;
        }
        else
        {
            flag.OwnerTeam = UwTeam.None;
            flag.State = UwFlagState.Down;
        }

        flag.Actor = UwTeam.None;
        args.Handled = true;
        _sound.Global(flag.State == UwFlagState.Raised ? "flag_taken" : "flag_down", -4f);
        Dirty(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<UwFlagComponent>();
        while (query.MoveNext(out var uid, out var flag))
        {
            if (flag.Worker is not { } worker || flag.WorkId is not { } id)
                continue;

            if (Deleted(worker) || !InRange(uid, worker, flag.Range))
                _doAfter.Cancel(id);
        }
    }

    private bool InRange(EntityUid flag, EntityUid worker, float range)
    {
        var flagXform = Transform(flag);
        var workerXform = Transform(worker);

        if (flagXform.MapID != workerXform.MapID)
            return false;

        var delta = _transform.GetWorldPosition(workerXform) - _transform.GetWorldPosition(flagXform);
        return delta.Length() <= range;
    }
}

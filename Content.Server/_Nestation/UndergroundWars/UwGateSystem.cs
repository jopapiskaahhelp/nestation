// Nestation New City CC BY-NC 3.0
using Content.Server.Chat.Managers;
using Content.Server.Explosion.EntitySystems;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwGateSystem : EntitySystem
{
    private static readonly SoundSpecifier BreachSound =
        new SoundPathSpecifier("/Audio/_Nestation/UndergroundWars/gate_breach.ogg");

    [Dependency] private UwSoundSystem _sound = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private UwTeamSystem _team = default!;
    [Dependency] private UwRoundSystem _round = default!;

    private readonly Dictionary<EntityUid, EntityUid?> _streams = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<UwGateComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<UwGateComponent, UwGateBombDoAfterEvent>(OnDoAfter);
    }

    private void OnActivate(Entity<UwGateComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        var user = args.User;
        var gate = ent.Comp;

        var team = _team.GetTeam(user);
        if (team == UwTeam.None)
        {
            _popup.PopupEntity(Loc.GetString("uw-flag-no-kpd"), ent, user);
            return;
        }

        if (_round.Phase != UwPhase.Assault)
        {
            _popup.PopupEntity(Loc.GetString("uw-gate-not-ready"), ent, user);
            return;
        }

        if (team != _round.Attacker)
        {
            _popup.PopupEntity(Loc.GetString("uw-gate-defender"), ent, user);
            return;
        }

        if (gate.Team == team)
        {
            _popup.PopupEntity(Loc.GetString("uw-gate-own"), ent, user);
            return;
        }

        if (gate.Worker != null)
        {
            _popup.PopupEntity(Loc.GetString("uw-gate-busy"), ent, user);
            return;
        }

        var doArgs = new DoAfterArgs(EntityManager, user, gate.BombTime, new UwGateBombDoAfterEvent(), ent, ent)
        {
            BreakOnMove = false,
            NeedHand = false,
            RequireCanInteract = true,
            DistanceThreshold = gate.Range,
        };

        if (!_doAfter.TryStartDoAfter(doArgs, out var id))
            return;

        gate.Worker = user;
        gate.WorkId = id;

        _popup.PopupEntity(Loc.GetString("uw-gate-start"), ent, user);
        _streams[ent] = _sound.At("bomb_gate", ent, 30f);
        _chat.DispatchServerAnnouncement(Loc.GetString("uw-gate-bomb-planting", ("team", TeamName(team))), UwColors.Of(team));
    }

    private void OnDoAfter(Entity<UwGateComponent> ent, ref UwGateBombDoAfterEvent args)
    {
        var gate = ent.Comp;

        if (gate.Worker != args.User)
            return;

        gate.Worker = null;
        gate.WorkId = null;
        _sound.Stop(_streams, ent);

        if (args.Cancelled)
        {
            _chat.DispatchServerAnnouncement(Loc.GetString("uw-gate-bomb-stopped"));
            return;
        }

        var team = _team.GetTeam(args.User);
        if (_round.Phase != UwPhase.Assault || team == UwTeam.None || team != _round.Attacker || gate.Team == team)
            return;

        args.Handled = true;

        _round.AttackersWin();
        _explosion.TriggerExplosive(ent, delete: false, user: args.User);
        _appearance.SetData(ent, UwGateVisuals.Breached, true);
        _audio.PlayPvs(BreachSound, ent, AudioParams.Default.WithMaxDistance(40f).WithVolume(4f));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<UwGateComponent>();
        while (query.MoveNext(out var uid, out var gate))
        {
            if (gate.Worker is not { } worker || gate.WorkId is not { } id)
                continue;

            if (Deleted(worker) || !InRange(uid, worker, gate.Range))
                _doAfter.Cancel(id);
        }
    }

    private bool InRange(EntityUid gate, EntityUid worker, float range)
    {
        var gateXform = Transform(gate);
        var workerXform = Transform(worker);

        if (gateXform.MapID != workerXform.MapID)
            return false;

        var delta = _transform.GetWorldPosition(workerXform) - _transform.GetWorldPosition(gateXform);
        return delta.Length() <= range;
    }

    private string TeamName(UwTeam team)
    {
        return Loc.GetString(team == UwTeam.Deep ? "uw-team-deep" : "uw-team-surface");
    }
}

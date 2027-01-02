// Nestation New City CC BY-NC 3.0
using System.Linq;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Actions;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.DoAfter;
using Content.Shared.Popups;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwMineSystem : EntitySystem
{
    private const float PlaceTime = 3f;
    private static readonly EntProtoId PlaceAction = "ActionUwPlaceMine";
    private static readonly EntProtoId Mine = "UwMine";

    [Dependency] private UwSoundSystem _sound = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private UwTeamSystem _team = default!;

    private readonly Dictionary<EntityUid, EntityUid?> _streams = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<UwMinerComponent, UwPlaceMineEvent>(OnPlace);
        SubscribeLocalEvent<UwMinerComponent, UwPlaceMineDoAfterEvent>(OnPlaced);
        SubscribeLocalEvent<UwMineComponent, StepTriggerAttemptEvent>(OnStep);
    }

    public void Grant(EntityUid mob)
    {
        EnsureComp<UwMinerComponent>(mob);
        _actions.AddAction(mob, PlaceAction);
    }

    private void OnPlace(Entity<UwMinerComponent> ent, ref UwPlaceMineEvent args)
    {
        if (args.Handled || _team.GetTeam(ent) == UwTeam.None)
            return;

        var doArgs = new DoAfterArgs(EntityManager, ent, PlaceTime, new UwPlaceMineDoAfterEvent(), ent)
        {
            BreakOnMove = true,
            NeedHand = false,
        };

        if (!_doAfter.TryStartDoAfter(doArgs))
            return;

        args.Handled = true;
        _popup.PopupEntity(Loc.GetString("uw-mine-start"), ent, ent);
        _streams[ent] = _sound.At("mine_dig", ent, 10f);
    }

    private void OnPlaced(Entity<UwMinerComponent> ent, ref UwPlaceMineDoAfterEvent args)
    {
        _sound.Stop(_streams, ent);

        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        var team = _team.GetTeam(ent);
        if (team == UwTeam.None)
            return;

        var mine = Spawn(Mine, Transform(ent).Coordinates.SnapToGrid(EntityManager));
        EnsureComp<UwMineComponent>(mine).Team = team;
        _sound.At("mine_armed", mine, 10f);

        foreach (var action in _actions.GetActions(ent).ToList())
        {
            if (MetaData(action).EntityPrototype?.ID == PlaceAction.Id)
                _actions.RemoveAction(action.Owner);
        }

        _popup.PopupEntity(Loc.GetString("uw-mine-placed"), ent, ent);
    }

    private void OnStep(Entity<UwMineComponent> ent, ref StepTriggerAttemptEvent args)
    {
        var ally = _team.GetTeam(args.Tripper) == ent.Comp.Team
                   || ent.Comp.Team == UwTeam.Deep && HasComp<UwKingComponent>(args.Tripper)
                   || TryComp<UwEliteComponent>(args.Tripper, out var elite) && elite.Enemy != ent.Comp.Team;

        if (ally)
            args.Cancelled = true;
    }
}

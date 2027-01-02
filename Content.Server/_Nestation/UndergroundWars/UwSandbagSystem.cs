// Nestation New City CC BY-NC 3.0
using System.Linq;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Coordinates.Helpers;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwSandbagSystem : EntitySystem
{
    private const float Range = 2.5f;
    private static readonly EntProtoId PlaceAction = "ActionUwSandbags";
    private static readonly EntProtoId Sandbag = "UwSandbag";

    [Dependency] private UwSoundSystem _sound = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TurfSystem _turf = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<UwSandbagBuilderComponent, UwSandbagActionEvent>(OnAction);
        SubscribeNetworkEvent<UwSandbagPlaceEvent>(OnPlace);
    }

    public void Grant(EntityUid mob)
    {
        EnsureComp<UwSandbagBuilderComponent>(mob);
        _actions.AddAction(mob, PlaceAction);
    }

    private void OnAction(Entity<UwSandbagBuilderComponent> ent, ref UwSandbagActionEvent args)
    {
        if (args.Handled || ent.Comp.Left <= 0 || !TryComp<ActorComponent>(ent, out var actor))
            return;

        args.Handled = true;
        RaiseNetworkEvent(new UwSandbagStartEvent(), actor.PlayerSession);
    }

    private void OnPlace(UwSandbagPlaceEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user
            || !TryComp<UwSandbagBuilderComponent>(user, out var builder)
            || builder.Left <= 0
            || !_blocker.CanInteract(user, null))
            return;

        var coordinates = GetCoordinates(msg.Coordinates);
        if (!coordinates.IsValid(EntityManager))
            return;

        var target = _transform.ToMapCoordinates(coordinates);
        var origin = _transform.GetMapCoordinates(user);
        if (target.MapId != origin.MapId
            || (target.Position - origin.Position).Length() > Range
            || _transform.GetGrid(coordinates) is not { } gridUid
            || !TryComp<MapGridComponent>(gridUid, out var grid))
            return;

        var tile = _maps.GetTileRef(gridUid, grid, coordinates);
        if (tile.Tile.IsEmpty || _turf.IsTileBlocked(tile, CollisionGroup.MidImpassable))
        {
            _popup.PopupEntity(Loc.GetString("uw-sandbag-blocked"), user, user);
            return;
        }

        var sandbag = Spawn(Sandbag, coordinates.SnapToGrid(EntityManager));
        _transform.SetLocalRotation(sandbag, msg.Direction.ToAngle());
        builder.Left--;
        _sound.At("sandbag_place", sandbag);
        _popup.PopupEntity(Loc.GetString("uw-sandbag-placed", ("left", builder.Left)), user, user);

        if (builder.Left > 0)
            return;

        foreach (var action in _actions.GetActions(user).ToList())
        {
            if (MetaData(action).EntityPrototype?.ID == PlaceAction.Id)
                _actions.RemoveAction(action.Owner);
        }
    }
}

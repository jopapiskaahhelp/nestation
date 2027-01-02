// Nestation New City CC BY-NC 3.0
using System.Linq;
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.GameObjects;
using Robust.Client.Placement;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwSandbagSystem : EntitySystem
{
    private static readonly EntProtoId Sandbag = "UwSandbag";

    [Dependency] private IPlacementManager _placement = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private SpriteSystem _sprites = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<UwSandbagStartEvent>(OnStart);
    }

    private void OnStart(UwSandbagStartEvent ev)
    {
        if (_player.LocalEntity is not { } user)
            return;

        _placement.Clear();
        _placement.BeginPlacing(new PlacementInformation
            {
                MobUid = user,
                PlacementOption = nameof(AlignUwSandbag),
                EntityType = Sandbag,
                Range = 2,
                IsTile = false,
                UseEditorContext = false,
            },
            new UwSandbagHijack(this));
    }

    public void Preview(PlacementManager manager)
    {
        if (_prototypes.TryIndex(Sandbag, out var prototype))
            manager.CurrentTextures = _sprites.GetPrototypeTextures(prototype).ToList();
    }

    public void Place(EntityCoordinates coordinates, Direction direction)
    {
        RaiseNetworkEvent(new UwSandbagPlaceEvent(GetNetCoordinates(coordinates), direction));
        _placement.Clear();
    }
}

public sealed class UwSandbagHijack : PlacementHijack
{
    private readonly UwSandbagSystem _system;

    public UwSandbagHijack(UwSandbagSystem system)
    {
        _system = system;
    }

    public override void StartHijack(PlacementManager manager)
    {
        base.StartHijack(manager);
        _system.Preview(manager);
    }

    public override bool HijackPlacementRequest(EntityCoordinates coordinates)
    {
        _system.Place(coordinates, Manager.Direction);
        return true;
    }
}

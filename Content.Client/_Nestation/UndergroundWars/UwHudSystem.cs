// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.Graphics;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwHudSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    private UwHudOverlay _overlay = default!;

    public bool Active => _overlay.IsActive;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new UwHudOverlay();
        _overlays.AddOverlay(_overlay);

        SubscribeNetworkEvent<UwHudStateEvent>(ev => _overlay.SetState(ev));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_overlay);
    }
}

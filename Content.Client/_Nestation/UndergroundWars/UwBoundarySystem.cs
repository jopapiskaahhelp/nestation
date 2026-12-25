// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.Graphics;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwBoundarySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    private UwBoundaryOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new UwBoundaryOverlay();
        _overlays.AddOverlay(_overlay);
        SubscribeNetworkEvent<UwBoundaryEvent>(ev => _overlay.SetTime(ev.TimeLeft));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_overlay);
    }
}

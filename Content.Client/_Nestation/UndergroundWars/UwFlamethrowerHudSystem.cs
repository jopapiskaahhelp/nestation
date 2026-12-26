// Nestation New City CC BY-NC 3.0
using Robust.Client.Graphics;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwFlamethrowerHudSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    private UwFlamethrowerOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlay = new UwFlamethrowerOverlay();
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_overlay);
    }
}

using Content.Shared._Nestation.BayonetCharge;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Player;

namespace Content.Client._Nestation.BayonetCharge;

public sealed partial class BayonetChargeOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IPlayerManager _player = default!;

    private BayonetChargeOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new BayonetChargeOverlay();
        _overlayManager.AddOverlay(_overlay);

        SubscribeLocalEvent<BayonetChargingComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<BayonetChargingComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<BayonetChargingComponent, LocalPlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<BayonetChargingComponent, LocalPlayerDetachedEvent>(OnDetached);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlayManager.RemoveOverlay(_overlay);
    }

    private void OnStartup(EntityUid uid, BayonetChargingComponent component, ComponentStartup args)
    {
        if (_player.LocalEntity == uid)
            _overlay.Active = true;
    }

    private void OnShutdown(EntityUid uid, BayonetChargingComponent component, ComponentShutdown args)
    {
        if (_player.LocalEntity == uid)
            _overlay.Active = false;
    }

    private void OnAttached(EntityUid uid, BayonetChargingComponent component, LocalPlayerAttachedEvent args)
    {
        _overlay.Active = true;
    }

    private void OnDetached(EntityUid uid, BayonetChargingComponent component, LocalPlayerDetachedEvent args)
    {
        _overlay.Active = false;
    }
}

// Nestation New City CC BY-NC 3.0
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Nestation.UndergroundWars;

public sealed partial class UwReloadGunSystem : EntitySystem
{
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<UwReloadGunComponent, ShotAttemptedEvent>(OnShotAttempted);
        SubscribeLocalEvent<UwReloadGunComponent, AmmoShotEvent>(OnAmmoShot);
    }

    private void OnShotAttempted(Entity<UwReloadGunComponent> ent, ref ShotAttemptedEvent args)
    {
        if (!ent.Comp.Reloading)
            return;

        args.Cancel();

        var left = (int) Math.Ceiling((ent.Comp.ReloadEnd - _timing.CurTime).TotalSeconds);
        if (left > 0)
            _popup.PopupClient(Loc.GetString("uw-gun-reloading", ("seconds", left)), ent, args.User);
    }

    private void OnAmmoShot(EntityUid uid, UwReloadGunComponent comp, AmmoShotEvent args)
    {
        if (!_net.IsServer || comp.Reloading || _gun.GetAmmoCount(uid) > 0)
            return;

        comp.Reloading = true;
        comp.ReloadEnd = _timing.CurTime + TimeSpan.FromSeconds(comp.ReloadTime);
        Dirty(uid, comp);

        if (Transform(uid).ParentUid is { Valid: true } holder)
            _popup.PopupEntity(Loc.GetString("uw-gun-reloading", ("seconds", (int) comp.ReloadTime)), uid, holder);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_net.IsServer)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<UwReloadGunComponent, BasicEntityAmmoProviderComponent>();
        while (query.MoveNext(out var uid, out var reload, out var basic))
        {
            if (!reload.Reloading || now < reload.ReloadEnd)
                continue;

            reload.Reloading = false;
            Dirty(uid, reload);
            _gun.UpdateBasicEntityAmmoCount((uid, basic), basic.Capacity ?? 0);
        }
    }
}

// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.GameTicking;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwCleanupSystem : EntitySystem
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private IGameTiming _timing = default!;

    private TimeSpan _next;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _next = TimeSpan.Zero);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        var flags = EntityQueryEnumerator<UwFlagComponent>();
        if (!flags.MoveNext(out _, out _))
            return;

        if (_next == TimeSpan.Zero)
            _next = now + Interval;

        if (now < _next)
            return;

        _next = now + Interval;

        var bullets = EntityQueryEnumerator<ProjectileComponent>();
        while (bullets.MoveNext(out var uid, out _))
        {
            if (!_container.IsEntityInContainer(uid))
                QueueDel(uid);
        }

        var casings = EntityQueryEnumerator<CartridgeAmmoComponent>();
        while (casings.MoveNext(out var uid, out var cartridge))
        {
            if (cartridge.Spent && !_container.IsEntityInContainer(uid))
                QueueDel(uid);
        }
    }
}

// Nestation New City CC BY-NC 3.0
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Nestation.UndergroundWars;

public sealed partial class UwFlamethrowerSystem : EntitySystem
{
    private static readonly TimeSpan StopDelay = TimeSpan.FromSeconds(0.25);

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<UwFlamethrowerComponent, ShotAttemptedEvent>(OnShotAttempted);
        SubscribeLocalEvent<UwFlamethrowerComponent, AmmoShotEvent>(OnAmmoShot);
    }

    private void OnShotAttempted(Entity<UwFlamethrowerComponent> ent, ref ShotAttemptedEvent args)
    {
        ent.Comp.LastAttempt = _timing.CurTime;

        if (ent.Comp.Empty || ent.Comp.Fuel <= 0f)
            args.Cancel();
    }

    private void OnAmmoShot(EntityUid uid, UwFlamethrowerComponent comp, AmmoShotEvent args)
    {
        if (!_net.IsServer || !TryComp<GunComponent>(uid, out var gun))
            return;

        comp.LastShot = _timing.CurTime;
        comp.Fuel -= args.FiredProjectiles.Count / (gun.FireRateModified * comp.BurnTime);

        if (comp.Fuel <= 0.001f)
        {
            comp.Fuel = 0f;
            comp.Empty = true;
            _audio.PlayPvs(UwSounds.Of("flame_empty"), uid);
        }

        Dirty(uid, comp);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_net.IsServer)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<UwFlamethrowerComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Empty && now - comp.LastAttempt > StopDelay)
            {
                comp.Empty = false;
                Dirty(uid, comp);
            }

            if (comp.Fuel >= 1f || now - comp.LastShot <= StopDelay)
                continue;

            comp.Fuel = MathF.Min(1f, comp.Fuel + frameTime / comp.RefillTime);
            Dirty(uid, comp);
        }
    }
}

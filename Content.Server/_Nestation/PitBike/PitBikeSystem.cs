using Content.Shared._Nestation.PitBike;
using Content.Shared.Buckle.Components;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.PitBike;

public sealed partial class PitBikeSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private VehicleSystem _vehicle = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PitBikeComponent, StrappedEvent>(OnStrapped);
    }

    private void OnStrapped(Entity<PitBikeComponent> bike, ref StrappedEvent args)
    {
        _audio.PlayPvs(bike.Comp.StartSound, bike, AudioParams.Default.WithVariation(0.05f));
        bike.Comp.NextPutt = _timing.CurTime + TimeSpan.FromSeconds(1.2);
        bike.Comp.Moving = false;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<PitBikeComponent, VehicleComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out var bike, out var vehicle, out var physics))
        {
            var speed = physics.LinearVelocity.Length();

            if (!_vehicle.HasOperator((uid, vehicle)))
            {
                bike.Moving = false;
                continue;
            }

            if (HasComp<PitBikeDriftingComponent>(uid) && _timing.CurTime >= bike.NextSkid)
            {
                bike.NextSkid = _timing.CurTime + TimeSpan.FromSeconds(bike.SkidInterval);
                _audio.PlayPvs(bike.SkidSound, uid, AudioParams.Default.WithVolume(bike.SkidVolume).WithVariation(0.06f));
            }

            if (speed < bike.MinSpeed)
            {
                if (speed < bike.MinSpeed * 0.5f)
                    bike.Moving = false;

                continue;
            }

            var now = _timing.CurTime;
            var t = Math.Clamp((speed - bike.MinSpeed) / (bike.MaxSpeed - bike.MinSpeed), 0f, 1f);

            if (!bike.Moving)
            {
                bike.Moving = true;
                bike.NextRun = now + TimeSpan.FromSeconds(bike.RevDelay);
                _audio.PlayPvs(bike.RevSound, uid, AudioParams.Default.WithVariation(0.04f));
            }

            if (now >= bike.NextRun)
            {
                bike.NextRun = now + TimeSpan.FromSeconds(bike.RunInterval);

                var run = AudioParams.Default
                    .WithPitchScale(MathHelper.Lerp(bike.RunMinPitch, bike.RunMaxPitch, t))
                    .WithVariation(0.03f);

                _audio.PlayPvs(bike.RunSound, uid, run);
            }

            if (now >= bike.NextPutt)
            {
                bike.NextPutt = now + TimeSpan.FromSeconds(MathHelper.Lerp(bike.SlowInterval, bike.FastInterval, t));

                var putt = AudioParams.Default
                    .WithVolume(bike.PuttVolume)
                    .WithPitchScale(MathHelper.Lerp(bike.MinPitch, bike.MaxPitch, t))
                    .WithVariation(0.08f);

                _audio.PlayPvs(bike.PuttSound, uid, putt);
            }
        }
    }
}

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

public sealed class PitBikeSystem : EntitySystem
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
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<PitBikeComponent, VehicleComponent, PhysicsComponent>();
        while (query.MoveNext(out var uid, out var bike, out var vehicle, out var physics))
        {
            if (_timing.CurTime < bike.NextPutt || !_vehicle.HasOperator((uid, vehicle)))
                continue;

            var speed = physics.LinearVelocity.Length();
            if (speed < bike.MinSpeed)
                continue;

            var t = Math.Clamp((speed - bike.MinSpeed) / (bike.MaxSpeed - bike.MinSpeed), 0f, 1f);

            bike.NextPutt = _timing.CurTime + TimeSpan.FromSeconds(MathHelper.Lerp(bike.SlowInterval, bike.FastInterval, t));

            var audio = AudioParams.Default
                .WithPitchScale(MathHelper.Lerp(bike.MinPitch, bike.MaxPitch, t))
                .WithVariation(0.08f);

            _audio.PlayPvs(bike.PuttSound, uid, audio);
        }
    }
}

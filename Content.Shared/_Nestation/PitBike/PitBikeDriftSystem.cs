using System.Numerics;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.Physics.Components;

namespace Content.Shared._Nestation.PitBike;

public sealed partial class PitBikeDriftSystem : EntitySystem
{
    [Dependency] private VehicleSystem _vehicle = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PitBikeDriftingComponent, RefreshFrictionModifiersEvent>(OnRefreshFriction);
    }

    private void OnRefreshFriction(Entity<PitBikeDriftingComponent> ent, ref RefreshFrictionModifiersEvent args)
    {
        var acceleration = 2.6f;
        var friction = 0.35f;

        if (TryComp<PitBikeComponent>(ent, out var bike))
        {
            acceleration = bike.DriftAcceleration;
            friction = bike.DriftFriction;
        }

        args.ModifyAcceleration(acceleration);
        args.ModifyFriction(friction);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (frameTime <= 0f)
            return;

        var query = EntityQueryEnumerator<PitBikeComponent, VehicleComponent, PhysicsComponent, InputMoverComponent>();
        while (query.MoveNext(out var uid, out var bike, out var vehicle, out var physics, out var mover))
        {
            var velocity = physics.LinearVelocity;
            var speed = velocity.Length();

            var state = CompOrNull<PitBikeDriftingComponent>(uid);
            var threshold = state != null ? bike.DriftMinSpeed * 0.6f : bike.DriftMinSpeed;

            var want = _vehicle.HasOperator((uid, vehicle))
                       && !mover.Sprinting
                       && mover.HasDirectionalMovement
                       && speed >= threshold;

            var omega = 0f;
            if (speed > 0.5f && bike.PrevVelocity.LengthSquared() > 0.25f)
            {
                var cross = bike.PrevVelocity.X * velocity.Y - bike.PrevVelocity.Y * velocity.X;
                var dot = Vector2.Dot(bike.PrevVelocity, velocity);
                omega = MathF.Atan2(cross, dot) / frameTime;
            }

            bike.PrevVelocity = velocity;

            if (!want)
            {
                if (state != null)
                {
                    RemComp<PitBikeDriftingComponent>(uid);
                    _movement.RefreshFrictionModifiers(uid);
                }

                continue;
            }

            if (state == null)
            {
                state = EnsureComp<PitBikeDriftingComponent>(uid);
                _movement.RefreshFrictionModifiers(uid);
            }

            if (MathF.Abs(omega) > bike.TurnThreshold)
            {
                var sign = omega > 0f ? 1 : -1;
                if (state.Sign != sign)
                {
                    state.Sign = sign;
                    Dirty(uid, state);
                }
            }
        }
    }
}

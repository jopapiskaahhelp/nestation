using Content.Shared._Nestation.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.Network;

namespace Content.Shared._Nestation.PitBike;

public sealed partial class PitBikeSeatsSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private VehicleSystem _vehicle = default!;
    [Dependency] private INetManager _net = default!;

    private readonly List<Entity<PitBikeRiderComponent>> _riders = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PitBikeSeatsComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<PitBikeSeatsComponent, UnstrappedEvent>(OnUnstrapped);
        SubscribeLocalEvent<PitBikeSeatsComponent, BuckleOffsetEvent>(OnBuckleOffset);
    }

    private void OnBuckleOffset(Entity<PitBikeSeatsComponent> bike, ref BuckleOffsetEvent args)
    {
        if (!TryComp(args.Buckle, out PitBikeRiderComponent? rider)
            || rider.Seat < 0
            || rider.Seat >= bike.Comp.Offsets.Count)
        {
            return;
        }

        args.Offset = bike.Comp.Offsets[rider.Seat];
    }

    private void OnStrapped(Entity<PitBikeSeatsComponent> bike, ref StrappedEvent args)
    {
        if (!_net.IsServer)
            return;

        var buckle = args.Buckle.Owner;
        var rider = EnsureComp<PitBikeRiderComponent>(buckle);

        if (rider.Bike != bike.Owner)
        {
            rider.Bike = bike.Owner;
            rider.Seat = -1;
            Dirty(buckle, rider);
        }

        Reseat(bike);
    }

    private void OnUnstrapped(Entity<PitBikeSeatsComponent> bike, ref UnstrappedEvent args)
    {
        if (!_net.IsServer)
            return;

        RemComp<PitBikeRiderComponent>(args.Buckle.Owner);
        Reseat(bike);
    }

    private void Reseat(Entity<PitBikeSeatsComponent> bike)
    {
        if (!TryComp(bike, out StrapComponent? strap) || bike.Comp.Offsets.Count == 0)
            return;

        _riders.Clear();

        foreach (var uid in strap.BuckledEntities)
        {
            if (TryComp(uid, out PitBikeRiderComponent? rider))
                _riders.Add((uid, rider));
        }

        _riders.Sort((a, b) => SeatKey(a.Comp).CompareTo(SeatKey(b.Comp)));

        for (var i = 0; i < _riders.Count; i++)
        {
            var seat = Math.Min(i, bike.Comp.Offsets.Count - 1);
            var rider = _riders[i];

            if (rider.Comp.Seat != seat)
            {
                rider.Comp.Seat = seat;
                Dirty(rider);
            }

            _transform.SetLocalPosition(rider.Owner, bike.Comp.Offsets[seat]);
        }
    }

    private static int SeatKey(PitBikeRiderComponent rider)
    {
        return rider.Seat < 0 ? int.MaxValue : rider.Seat;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_net.IsServer)
            return;

        var query = EntityQueryEnumerator<PitBikeSeatsComponent, VehicleComponent, StrapComponent>();
        while (query.MoveNext(out var uid, out _, out var vehicle, out var strap))
        {
            if (vehicle.Operator != null || strap.BuckledEntities.Count == 0)
                continue;

            foreach (var rider in strap.BuckledEntities)
            {
                if (!TryComp(rider, out PitBikeRiderComponent? seat) || seat.Seat != 0)
                    continue;

                _vehicle.TrySetOperator((uid, vehicle), rider);
                break;
            }
        }
    }
}

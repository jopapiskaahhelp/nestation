// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineEmplacementSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mobState = default!;

    private static readonly Vector2[] Neighbors =
    {
        new(-1, -1), new(0, -1), new(1, -1),
        new(-1, 0), new(1, 0),
        new(-1, 1), new(0, 1), new(1, 1),
    };

    private int _nestSpawnCounter;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MarineEmplacementComponent, MapInitEvent>(OnInit);
    }

    private void OnInit(Entity<MarineEmplacementComponent> ent, ref MapInitEvent args)
    {
        // v5.0: Free mobile LMG gunners on ~50% of map nests (~11 heavy gunners across Hajin, zero static cages!)
        ent.Comp.Destroyed = true;
        _nestSpawnCounter++;
        if (_nestSpawnCounter % 2 != 1)
            return;

        var xform = Transform(ent);
        var rotation = xform.LocalRotation;

        var gunner = Spawn(ent.Comp.Gunner, xform.Coordinates);
        _transform.SetLocalRotation(gunner, rotation);
        ent.Comp.GunnerUid = gunner;

        if (TryComp<MarineComponent>(gunner, out var marine))
        {
            marine.Emplacement = null;
            marine.Static = false;
            marine.CanRemanEmplacement = false;
            marine.CanBuild = false;
        }
    }

    public void GunnerDied(EntityUid controller)
    {
        if (!TryComp<MarineEmplacementComponent>(controller, out var comp) || comp.Destroyed)
            return;

        comp.Destroyed = true;
        comp.GunnerUid = null;
        comp.ClaimedBy = null;
        comp.GunnerDiedAt = _timing.CurTime;

        if (comp.SeatUid is { } seat && TryComp<MarineGunSeatComponent>(seat, out var seatComp))
        {
            seatComp.Active = false;
            ReleaseAll(seatComp);
        }
    }

    public bool IsAvailableForReman(EntityUid controller, EntityUid claimant, TimeSpan now)
    {
        // Disabled in v4.0: no static barricade/turret binding for AI soldiers
        return false;
    }

    public bool TryFindAndClaimReman(EntityUid claimant, Vector2 pos, MapId map, float maxRange, TimeSpan now, out EntityUid bestEmplacement)
    {
        bestEmplacement = default;
        var bestDist = maxRange;
        var found = false;

        var query = EntityQueryEnumerator<MarineEmplacementComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapID != map)
                continue;

            if (!IsAvailableForReman(uid, claimant, now))
                continue;

            var d = (_transform.GetWorldPosition(xform) - pos).Length();
            if (d >= bestDist)
                continue;

            bestDist = d;
            bestEmplacement = uid;
            found = true;
        }

        if (found && TryComp<MarineEmplacementComponent>(bestEmplacement, out var chosen))
            chosen.ClaimedBy = claimant;

        return found;
    }

    public void ReleaseClaim(EntityUid controller, EntityUid claimant)
    {
        if (TryComp<MarineEmplacementComponent>(controller, out var comp) && comp.ClaimedBy == claimant)
            comp.ClaimedBy = null;
    }

    public bool TryOccupyEmplacement(EntityUid controller, EntityUid soldier, MarineComponent soldierComp)
    {
        if (!TryComp<MarineEmplacementComponent>(controller, out var comp))
            return false;

        if (comp.GunnerUid is { } existing && Exists(existing) && _mobState.IsAlive(existing))
            return false;

        _transform.SetCoordinates(soldier, Transform(controller).Coordinates);
        comp.GunnerUid = soldier;
        comp.ClaimedBy = null;
        comp.Destroyed = false;
        soldierComp.Emplacement = controller;
        return true;
    }

    private void ReleaseAll(MarineGunSeatComponent seat)
    {
        foreach (var gun in seat.Holders.Values)
        {
            if (Exists(gun))
                QueueDel(gun);
        }

        seat.Holders.Clear();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var seats = EntityQueryEnumerator<MarineGunSeatComponent, TransformComponent>();

        while (seats.MoveNext(out var uid, out var seat, out var xform))
        {
            if (now < seat.NextCheck || !seat.Active)
                continue;

            seat.NextCheck = now + TimeSpan.FromSeconds(0.3);
            var pos = _transform.GetWorldPosition(xform);

            var drop = new List<EntityUid>();
            foreach (var (user, gun) in seat.Holders)
            {
                if (!Exists(user) || _mobState.IsIncapacitated(user)
                    || (_transform.GetWorldPosition(user) - pos).Length() > seat.Radius + 0.4f)
                {
                    drop.Add(user);
                }
            }

            foreach (var user in drop)
            {
                if (seat.Holders.Remove(user, out var gun) && Exists(gun))
                    QueueDel(gun);
            }

            var coords = new MapCoordinates(pos, xform.MapID);
            foreach (var (user, _) in _lookup.GetEntitiesInRange<ActorComponent>(coords, seat.Radius, LookupFlags.Dynamic | LookupFlags.Uncontained))
            {
                if (seat.Holders.ContainsKey(user) || HasComp<MarineComponent>(user)
                    || !HasComp<HandsComponent>(user) || _mobState.IsIncapacitated(user))
                {
                    continue;
                }

                var gun = Spawn(seat.Gun, Transform(user).Coordinates);
                if (!_hands.TryForcePickupAnyHand(user, gun, checkActionBlocker: false))
                {
                    QueueDel(gun);
                    continue;
                }

                seat.Holders[user] = gun;
            }
        }
    }
}

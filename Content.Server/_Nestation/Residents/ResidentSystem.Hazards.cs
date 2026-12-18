// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NPC.Components;
using Content.Shared.Atmos;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Electrocution;
using Content.Shared.Zombies;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    [Dependency] private AtmosphereSystem _atmos = default!;

    private const float AirDanger = Atmospherics.WarningLowPressure;
    private const float AirSafe = Atmospherics.WarningLowPressure + 15f;

    private readonly Dictionary<EntityUid, TimeSpan> _shockedDoors = new();
    private readonly Dictionary<EntityUid, (TimeSpan Until, bool Low)> _airlessCache = new();

    private void InitializeHazards()
    {
        SubscribeLocalEvent<ResidentComponent, ElectrocutedEvent>(OnResidentElectrocuted);
    }

    private void OnResidentElectrocuted(EntityUid uid, ResidentComponent comp, ElectrocutedEvent args)
    {
        if (args.SourceUid is not { } source || !HasComp<DoorComponent>(source) || !HasComp<ElectrifiedComponent>(source))
            return;

        _shockedDoors[source] = _timing.CurTime + TimeSpan.FromMinutes(10);
        MarkBad(comp, source, 600f);

        if (OffCooldown(comp, source, "door-shocked", 20f))
            Say(uid, comp, "door-shocked", force: true);
    }

    private bool TryAvoidShockedDoor(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (_shockedDoors.Count == 0)
            return false;

        if (!TryComp<NPCSteeringComponent>(uid, out var steering) || steering.Status != SteeringStatus.Moving)
            return false;

        var pos = _transform.GetWorldPosition(xform);
        var velocity = _physics.GetMapLinearVelocity(uid);
        var heading = velocity.LengthSquared() > 0.04f ? Vector2.Normalize(velocity) : Vector2.Zero;

        foreach (var (door, until) in _shockedDoors.ToArray())
        {
            if (now >= until || !Exists(door) || !TryComp<ElectrifiedComponent>(door, out var electrified)
                || !electrified.Enabled || !_receiver.IsPowered(door))
            {
                _shockedDoors.Remove(door);
                continue;
            }

            if (!TryComp<DoorComponent>(door, out var doorComp) || doorComp.State == DoorState.Open)
                continue;

            var doorXform = Transform(door);
            if (doorXform.MapID != xform.MapID)
                continue;

            var delta = _transform.GetWorldPosition(doorXform) - pos;
            var distance = delta.LengthSquared();
            if (distance > 9f || distance < 0.01f)
                continue;

            if (heading != Vector2.Zero && Vector2.Dot(Vector2.Normalize(delta), heading) < 0.35f)
                continue;

            StopMoving(uid);
            MarkBad(comp, door, 300f);

            if (comp.State == ResidentState.Travel)
            {
                GiveUpTravel(uid, comp, "door-shocked");
            }
            else
            {
                comp.State = ResidentState.Idle;
                comp.Goal = null;
                comp.PauseUntil = now + TimeSpan.FromSeconds(1);
            }

            return true;
        }

        return false;
    }

    private float AirPressure(EntityUid uid)
    {
        return _atmos.GetContainingMixture(uid)?.Pressure ?? 0f;
    }

    private bool WaypointAirless(EntityUid waypoint, TimeSpan now)
    {
        if (_airlessCache.TryGetValue(waypoint, out var cached) && now < cached.Until)
            return cached.Low;

        var low = AirPressure(waypoint) < AirSafe;
        _airlessCache[waypoint] = (now + TimeSpan.FromSeconds(8), low);
        return low;
    }

    private bool ThinkAir(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (HasComp<ZombieComponent>(uid) || HasComp<ResidentZombieComponent>(uid))
            return false;

        if (TryComp<SecurityCadetComponent>(uid, out var cadet) && cadet.Mode != CadetMode.None)
            return false;

        if (!comp.AirEscaping)
        {
            if (now < comp.NextAirCheck)
                return false;

            comp.NextAirCheck = now + TimeSpan.FromSeconds(1);

            if (AirPressure(uid) >= AirDanger)
                return false;

            StartAirEscape(uid, comp, xform, now);
            return true;
        }

        if (AirPressure(uid) >= AirSafe)
        {
            if (comp.AirSafeSince == TimeSpan.Zero)
                comp.AirSafeSince = now;
        }
        else
        {
            comp.AirSafeSince = TimeSpan.Zero;
        }

        if ((comp.AirSafeSince != TimeSpan.Zero && now - comp.AirSafeSince >= TimeSpan.FromSeconds(2)) || now >= comp.AirUntil)
        {
            EndAirEscape(uid, comp, now);
            return true;
        }

        if (comp.AirSafeSince == TimeSpan.Zero
            && (!TryComp<NPCSteeringComponent>(uid, out var steering) || steering.Status != SteeringStatus.Moving)
            && now >= comp.NextFleeRepath)
        {
            comp.NextFleeRepath = now + TimeSpan.FromSeconds(1.5f);

            if (comp.AirGoal is { } failed)
                MarkBad(comp, failed, 120f);

            PickAirGoal(uid, comp, xform, now);
        }

        return true;
    }

    private void StartAirEscape(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        RemComp<NPCMeleeCombatComponent>(uid);
        StopMoving(uid);
        ReleasePose(uid, comp);

        comp.AirEscaping = true;
        comp.AirSafeSince = TimeSpan.Zero;
        comp.AirUntil = now + TimeSpan.FromSeconds(40);
        comp.State = ResidentState.Flee;
        comp.Target = null;
        comp.Goal = null;
        comp.TaskKind = ResidentTaskKind.None;
        comp.TaskTarget = null;
        comp.FleeUntil = comp.AirUntil;

        Say(uid, comp, "no-air", force: true);
        PickAirGoal(uid, comp, xform, now);
    }

    private void PickAirGoal(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(xform);
        WaypointInfo? best = null;
        var bestDistance = float.MaxValue;

        foreach (var info in _waypoints)
        {
            if (info.Map != xform.MapID || IsBad(comp, info.Uid))
                continue;

            var distance = (info.Pos - pos).LengthSquared();
            if (distance >= bestDistance || WaypointAirless(info.Uid, now))
                continue;

            best = info;
            bestDistance = distance;
        }

        comp.Walking = false;

        if (best == null)
        {
            comp.AirGoal = null;
            PickFleeGoal(uid, comp, now);
            return;
        }

        comp.AirGoal = best.Uid;
        GoTo(uid, comp, Transform(best.Uid).Coordinates, 1.2f, false);
    }

    private void EndAirEscape(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        StopMoving(uid);
        comp.AirEscaping = false;
        comp.AirGoal = null;
        comp.AirSafeSince = TimeSpan.Zero;
        comp.NextAirCheck = now + TimeSpan.FromSeconds(2);
        comp.State = ResidentState.Idle;
        comp.Walking = true;
        comp.Goal = null;
        comp.PauseUntil = now + TimeSpan.FromSeconds(_random.NextFloat(1.5f, 3f));
        Say(uid, comp, "relief", force: true);
    }
}

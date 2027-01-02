// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Shared.Doors.Components;
using Content.Shared.Storage.Components;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private static readonly TimeSpan ZombieCalm = TimeSpan.FromMinutes(10);

    private static readonly HashSet<string> ZombieSightIds = new()
    {
        "zombie-first", "zombie-seen", "zombie-near", "zombie-horde", "zombie-bitten", "zombie-resident-turned", "zombie-friend-turned",
    };

    private int CountZombies(MapCoordinates coords, float range, EntityUid? ignore)
    {
        var count = 0;
        foreach (var zombie in _lookup.GetEntitiesInRange<ZombieComponent>(coords, range, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (zombie.Owner == ignore || !_mobState.IsAlive(zombie.Owner))
                continue;

            count++;
        }

        return count;
    }

    private void MarkZombieSeen(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (HasComp<SecurityCadetComponent>(uid))
            return;

        var first = !comp.ZombieAware;
        comp.ZombieEverSeen = true;
        comp.ZombieLastSeen = now;
        comp.ZombieSightings++;
        comp.ZombieAreas[comp.Area] = now;

        if (first)
        {
            comp.ZombieAware = true;
            ChooseMode(uid, comp, now);
        }

        if (now >= comp.NextAlarm)
            AlarmNearby(uid, comp, now);
    }

    private void AlarmNearby(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        comp.NextAlarm = now + TimeSpan.FromSeconds(20);
        var coords = _transform.GetMapCoordinates(uid);

        foreach (var other in _lookup.GetEntitiesInRange<ResidentComponent>(coords, 15f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other.Owner == uid || !_mobState.IsAlive(other.Owner) || HasComp<ZombieComponent>(other.Owner))
                continue;

            HearZombieAlarm(other.Owner, other.Comp, comp.Area, NameOf(uid), _timing.CurTime);
        }
    }

    private void HearZombieAlarm(EntityUid uid, ResidentComponent comp, string area, string source, TimeSpan now)
    {
        if (HasComp<SecurityCadetComponent>(uid))
            return;

        var was = comp.ZombieAware;
        comp.ZombieEverSeen = true;
        comp.ZombieLastSeen = now;
        comp.ZombieAreas[area] = now;

        if (was)
            return;

        comp.ZombieAware = true;
        comp.Fear = Math.Min(1f, comp.Fear + 0.3f);
        Schedule(comp, "zombie-warned", source, string.Empty, _random.NextFloat(0.5f, 2f), area);
        ChooseMode(uid, comp, now);
        Remember(comp, "zombie-warned", $"Услышал тревогу о зомби в районе: {ResidentCatalog.AreaName(area)}", null, 2.5f);
    }

    private void ChooseMode(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        var hp = HealthFraction(uid);
        var armed = HasMeleeWeapon(uid);
        SurvivalMode mode;

        if (armed && (comp.Courage > 0.5f || comp.Traits.HasFlag(ResidentTrait.Aggressive)))
            mode = SurvivalMode.Defend;
        else if (comp.Traits.HasFlag(ResidentTrait.Coward) || comp.Courage < 0.4f || hp < 0.5f)
            mode = SurvivalMode.Hide;
        else if (comp.Courage > 0.55f || comp.Traits.HasFlag(ResidentTrait.Aggressive) || comp.Traits.HasFlag(ResidentTrait.Hardworking))
            mode = SurvivalMode.Arm;
        else
            mode = SurvivalMode.Barricade;

        if (mode == SurvivalMode.Arm && comp.Traits.HasFlag(ResidentTrait.Paranoid))
            mode = SurvivalMode.Barricade;

        SetMode(uid, comp, mode, now);
    }

    private void SetMode(EntityUid uid, ResidentComponent comp, SurvivalMode mode, TimeSpan now)
    {
        comp.Mode = mode;
        comp.ModeStarted = now;
        comp.ModeUntil = now + TimeSpan.FromMinutes(6);
        comp.BarricadePhase = 0;
        comp.Anchor = _transform.GetWorldPosition(uid);

        if (comp.State != ResidentState.Flee && comp.State != ResidentState.Fight && comp.State != ResidentState.Task)
        {
            if (!IsObstacleBusy(uid))
                StopMoving(uid);

            ReleasePose(uid, comp);
            comp.State = ResidentState.Idle;
            comp.Goal = null;
        }

        var phrase = mode switch
        {
            SurvivalMode.Arm => "zombie-arm",
            SurvivalMode.Barricade => "zombie-barricade-start",
            SurvivalMode.Hide => "zombie-hide-start",
            SurvivalMode.Defend => "zombie-defend",
            SurvivalMode.Scout => "zombie-scout",
            _ => string.Empty,
        };

        if (phrase != string.Empty)
            Schedule(comp, phrase, string.Empty, string.Empty, _random.NextFloat(1f, 3f));
    }

    private void CalmDown(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        comp.ZombieAware = false;
        comp.Mode = SurvivalMode.None;
        comp.BarricadePhase = 0;
        comp.ZombieAreas.Clear();
        comp.Anchor = null;

        if (comp.HiddenIn != null)
            Emerge(uid, comp, now);

        foreach (var door in comp.BoltedDoors)
        {
            if (Exists(door) && TryComp<DoorBoltComponent>(door, out var bolt))
                _door.SetBoltsDown((door, bolt), false, uid);
        }

        comp.BoltedDoors.Clear();
        Say(uid, comp, "zombie-calm", force: true);
        Remember(comp, "zombie-calm", "Зомби давно не видно, я успокоился", null, 1f);
        comp.State = ResidentState.Idle;
    }

    private bool ThinkOutbreak(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (!comp.ZombieAware)
            return false;

        if (now - comp.ZombieLastSeen > ZombieCalm)
        {
            CalmDown(uid, comp, now);
            return false;
        }

        WarnUnaware(uid, comp, now);

        if (now >= comp.ModeUntil)
        {
            if (comp.Mode == SurvivalMode.Barricade || comp.Mode == SurvivalMode.Hide)
                SetMode(uid, comp, SurvivalMode.Scout, now);
            else
                ChooseMode(uid, comp, now);
        }

        switch (comp.Mode)
        {
            case SurvivalMode.Arm:
                return ThinkArm(uid, comp, now);
            case SurvivalMode.Defend:
                return ThinkDefend(uid, comp, xform, now);
            case SurvivalMode.Barricade:
                return ThinkBarricade(uid, comp, xform, now);
            case SurvivalMode.Hide:
                return ThinkHide(uid, comp, now);
            default:
                return false;
        }
    }

    private void WarnUnaware(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (now - comp.ZombieLastSeen > TimeSpan.FromMinutes(4) || !OffCooldown(comp, uid, "warn-others", 12f))
            return;

        var coords = _transform.GetMapCoordinates(uid);
        foreach (var other in _lookup.GetEntitiesInRange<ResidentComponent>(coords, 8f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            var id = other.Owner;
            if (id == uid || other.Comp.ZombieAware || HasComp<ZombieComponent>(id) || !_mobState.IsAlive(id) || !_examine.InRangeUnOccluded(uid, id, 8f))
                continue;

            var area = LatestZombieArea(comp);
            HearZombieAlarm(id, other.Comp, area, NameOf(uid), now);
            Say(uid, comp, "gossip-zombie", NameOf(id), area: area, force: true);
            return;
        }
    }

    private bool ThinkArm(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (HasMeleeWeapon(uid))
        {
            SetMode(uid, comp, SurvivalMode.Defend, now);
            Say(uid, comp, "zombie-weapon-found", force: true);
            return false;
        }

        if (now - comp.ModeStarted > TimeSpan.FromSeconds(120) || !SearchForNeed(uid, comp, NeedKind.Weapon, now))
        {
            Say(uid, comp, "zombie-weapon-none", force: true);
            SetMode(uid, comp, comp.Courage < 0.5f ? SurvivalMode.Hide : SurvivalMode.Barricade, now);
            return false;
        }

        return true;
    }

    private bool ThinkDefend(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(xform);
        comp.Anchor ??= pos;

        if (!HasMeleeWeapon(uid) && now - comp.ModeStarted > TimeSpan.FromSeconds(20))
        {
            SetMode(uid, comp, SurvivalMode.Arm, now);
            return false;
        }

        if (comp.State == ResidentState.Travel)
            return false;

        if ((pos - comp.Anchor.Value).Length() > 8f)
        {
            if (TryResolveNear(xform.MapID, comp.Anchor.Value, out var back))
            {
                comp.Goal = back;
                comp.State = ResidentState.Travel;
                comp.TravelDeadline = now + TimeSpan.FromSeconds(40);
                comp.LastPos = null;
                comp.LastMoved = now;
                GoTo(uid, comp, back, 1.5f, true);
            }

            return true;
        }

        if (now >= comp.NextWander)
        {
            comp.NextWander = now + TimeSpan.FromSeconds(_random.NextFloat(8f, 16f));
            if (_random.Prob(0.2f))
                Say(uid, comp, "zombie-listen");

            if (TryPickNearbyPoint(uid, 4f, out var coords) && (_transform.ToMapCoordinates(coords).Position - comp.Anchor.Value).Length() < 8f)
                GoTo(uid, comp, coords, 0.8f, true);
        }

        return true;
    }

    private WaypointInfo? PickRefuge(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        var pos = _transform.GetWorldPosition(xform);
        WaypointInfo? best = null;
        var bestScore = float.MaxValue;

        foreach (var info in _waypoints)
        {
            if (info.Map != xform.MapID || IsBad(comp, info.Uid))
                continue;

            var rank = Array.IndexOf(ResidentCatalog.RefugeAreas, info.Area);
            if (rank < 0)
                continue;

            if (comp.ZombieAreas.TryGetValue(info.Area, out var seen) && now - seen < ZombieCalm)
                continue;

            var score = rank * 4f + (info.Pos - pos).Length() / 8f;
            if (comp.RefugeArea == info.Area)
                score -= 12f;

            if (score >= bestScore)
                continue;

            bestScore = score;
            best = info;
        }

        return best;
    }

    private bool ThinkBarricade(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (comp.BarricadePhase == 0)
        {
            if (comp.State == ResidentState.Travel)
                return false;

            if (Array.IndexOf(ResidentCatalog.RefugeAreas, comp.Area) >= 0 && comp.State == ResidentState.Dwell)
            {
                comp.BarricadePhase = 1;
                return true;
            }

            var refuge = PickRefuge(uid, comp, xform, now);
            if (refuge == null)
            {
                comp.BarricadePhase = 1;
                return true;
            }

            comp.RefugeArea = refuge.Area;
            Say(uid, comp, "nav-safe-room", area: refuge.Area);
            if (BeginTravel(uid, comp, refuge, now))
            {
                comp.Walking = comp.Fear < 0.6f;
                return false;
            }

            comp.BarricadePhase = 1;
            return true;
        }

        if (comp.BarricadePhase == 1)
        {
            var coords = _transform.GetMapCoordinates(uid);
            EntityUid? best = null;
            var bestDist = float.MaxValue;

            // Only doors of the refuge room we are standing in, never corridor doors.
            HashSet<Vector2i>? room = null;
            MapGridComponent? roomGrid = null;
            if (Array.IndexOf(ResidentCatalog.RefugeAreas, comp.Area) >= 0
                && TryGetTile(xform.Coordinates, out var gridUid, out var grid, out var start))
            {
                room = FloodRoom(uid, gridUid, grid, start);
                roomGrid = grid;
                if (room.Count >= CadetRoomLimit)
                    room = null;
            }

            foreach (var (door, _) in _lookup.GetEntitiesInRange<DoorBoltComponent>(coords, 9f, LookupFlags.Static | LookupFlags.Dynamic))
            {
                if (room == null || IsBad(comp, door) || comp.BoltedDoors.Contains(door))
                    continue;

                var tile = _maps.WorldToTile(Transform(door).GridUid ?? EntityUid.Invalid, roomGrid!, _transform.GetWorldPosition(door));
                if (!CadetSteps.Any(step => room.Contains(tile + step)))
                    continue;

                var dist = (_transform.GetWorldPosition(door) - coords.Position).Length();
                if (dist >= bestDist)
                    continue;

                bestDist = dist;
                best = door;
            }

            if (best is { } target && comp.BoltedDoors.Count < 4)
            {
                StartTask(uid, comp, ResidentTaskKind.Door, target, "barricade", 25f, now);
                return true;
            }

            comp.BarricadePhase = 2;
            Say(uid, comp, "zombie-barricaded", force: true);
            return true;
        }

        comp.DwellUntil = now + TimeSpan.FromMinutes(5);
        comp.State = ResidentState.Dwell;

        if (now >= comp.NextWander)
        {
            comp.NextWander = now + TimeSpan.FromSeconds(_random.NextFloat(30f, 70f));
            if (_random.Prob(0.5f))
                Say(uid, comp, "zombie-listen");
        }

        if (now - comp.ModeStarted > TimeSpan.FromMinutes(5))
            SetMode(uid, comp, SurvivalMode.Scout, now);

        return true;
    }

    private void PerformDoor(EntityUid uid, ResidentComponent comp, EntityUid door, TimeSpan now)
    {
        MarkBad(comp, door, 600f);

        if (TryComp<DoorComponent>(door, out var doorComp))
            _door.TryClose(door, doorComp, uid);

        if (TryComp<DoorBoltComponent>(door, out var bolt) && !_door.IsBolted(door, bolt))
        {
            _door.SetBoltsDown((door, bolt), true, uid);
            comp.BoltedDoors.Add(door);
            Say(uid, comp, "zombie-barricade-door", force: true);
        }

        EndTask(uid, comp, true);
        comp.State = ResidentState.Dwell;
    }

    private bool ThinkHide(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        var coords = _transform.GetMapCoordinates(uid);
        EntityUid? best = null;
        var bestDist = float.MaxValue;

        foreach (var (locker, storage) in _lookup.GetEntitiesInRange<EntityStorageComponent>(coords, 40f, LookupFlags.Static | LookupFlags.Dynamic))
        {
            if (IsBad(comp, locker) || _lock.IsLocked(locker) || storage.Contents.ContainedEntities.Count >= storage.Capacity)
                continue;

            var dist = (_transform.GetWorldPosition(locker) - coords.Position).Length();
            if (dist >= bestDist)
                continue;

            bestDist = dist;
            best = locker;
        }

        if (best is not { } spot)
        {
            SetMode(uid, comp, SurvivalMode.Barricade, now);
            return false;
        }

        StartTask(uid, comp, ResidentTaskKind.HideSpot, spot, "hide", 60f, now);
        return true;
    }

    private void PerformHide(EntityUid uid, ResidentComponent comp, EntityUid locker, TimeSpan now)
    {
        if (!TryComp<EntityStorageComponent>(locker, out var storage) || _lock.IsLocked(locker))
        {
            MarkBad(comp, locker, 300f);
            EndTask(uid, comp, false);
            return;
        }

        if (storage.Open)
            _storage.TryCloseStorage(locker, uid);

        if (!_storage.CanInsert(uid, locker, storage) || !_storage.Insert(uid, locker, storage))
        {
            MarkBad(comp, locker, 300f);
            EndTask(uid, comp, false);
            SetMode(uid, comp, SurvivalMode.Barricade, now);
            return;
        }

        comp.HiddenIn = locker;
        comp.HiddenSince = now;
        comp.LastZombieNear = now;
        EndTask(uid, comp, false);
        Say(uid, comp, "zombie-hide-inside", force: true);
    }

    private void ThinkHidden(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (comp.HiddenIn is not { } locker || !Exists(locker))
        {
            comp.HiddenIn = null;
            return;
        }

        var coords = _transform.GetMapCoordinates(locker);
        if (CountZombies(coords, 6f, null) > 0)
            comp.LastZombieNear = now;

        var calm = now - comp.ZombieLastSeen > ZombieCalm;
        var safe = now - comp.HiddenSince > TimeSpan.FromSeconds(150) && now - comp.LastZombieNear > TimeSpan.FromSeconds(45);

        if (calm || safe)
        {
            Emerge(uid, comp, now);
            if (!calm)
                SetMode(uid, comp, SurvivalMode.Scout, now);

            return;
        }

        if (_random.Prob(0.01f))
            Say(uid, comp, "zombie-hide-inside");
    }

    private void Emerge(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (comp.HiddenIn is { } locker && Exists(locker))
            _storage.TryOpenStorage(uid, locker);

        comp.HiddenIn = null;
        comp.PauseUntil = now + TimeSpan.FromSeconds(2);
        Say(uid, comp, "zombie-hide-out", force: true);
    }

    private void UpdateInfection(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (!HasComp<PendingZombieComponent>(uid))
        {
            comp.Infected = false;
            comp.SeeksCure = false;
            return;
        }

        if (!comp.Infected)
        {
            comp.Infected = true;
            comp.SeeksCure = _random.Prob(0.5f);
            comp.NextInfectedLine = now + TimeSpan.FromSeconds(45);
            Respond(uid, comp, "zombie-infected", null, 0.2f, Stimulus.Noise);
            return;
        }

        if (now >= comp.NextInfectedLine)
        {
            comp.NextInfectedLine = now + TimeSpan.FromSeconds(_random.NextFloat(50f, 90f));
            Say(uid, comp, "zombie-infected-late", force: true);
        }
    }

    private Reaction DecideZombie(EntityUid uid, ResidentComponent comp, string id, EntityUid? subject)
    {
        var hp = HealthFraction(uid);
        var armed = HasMeleeWeapon(uid);
        var hasSubject = subject is { } s && Exists(s) && _mobState.IsAlive(s);
        var dist = hasSubject ? (_transform.GetWorldPosition(subject!.Value) - _transform.GetWorldPosition(uid)).Length() : 99f;

        if (id == "zombie-bitten")
            return armed && comp.Courage > 0.5f && hp > 0.5f && hasSubject ? Reaction.Fight : Reaction.Flee;

        if (id == "zombie-resident-turned" || id == "zombie-friend-turned")
            return dist < 7f ? Reaction.Flee : Reaction.None;

        if (comp.Mode == SurvivalMode.Defend && armed && hp > 0.5f && id != "zombie-horde" && hasSubject && dist < 8f)
            return Reaction.Fight;

        if (id == "zombie-horde" && dist < 12f)
            return Reaction.Flee;

        return dist < 6f ? Reaction.Flee : Reaction.None;
    }

    private void ShareKnowledge(EntityUid uid, ResidentComponent comp, EntityUid partner, ResidentComponent partnerComp, TimeSpan now)
    {
        if (comp.ZombieAware && !partnerComp.ZombieAware)
        {
            var area = LatestZombieArea(comp);
            HearZombieAlarm(partner, partnerComp, area, NameOf(uid), now);
            Say(uid, comp, "gossip-zombie", NameOf(partner), area: area, force: true);
            return;
        }

        if (comp.ZombieAware && partnerComp.ZombieAware)
        {
            foreach (var (area, seen) in comp.ZombieAreas)
            {
                if (!partnerComp.ZombieAreas.TryGetValue(area, out var theirs) || theirs < seen)
                    partnerComp.ZombieAreas[area] = seen;
            }

            if (comp.ZombieLastSeen > partnerComp.ZombieLastSeen)
                partnerComp.ZombieLastSeen = comp.ZombieLastSeen;
        }

        var shared = 0;
        for (var i = comp.KnownLoot.Count - 1; i >= 0 && shared < 3; i--)
        {
            var known = comp.KnownLoot[i];
            if (!Exists(known.Entity) || partnerComp.KnownLoot.Exists(other => other.Entity == known.Entity && other.Category == known.Category))
                continue;

            LearnLoot(partnerComp, known.Entity, known.Category, known.IsLocker, known.Area);
            if (shared == 0)
                Say(uid, comp, "loot-share", NameOf(partner), known.Category, true, known.Area);

            shared++;
        }
    }

    private string LatestZombieArea(ResidentComponent comp)
    {
        var best = comp.Area;
        var bestTime = TimeSpan.MinValue;
        foreach (var (area, seen) in comp.ZombieAreas)
        {
            if (seen <= bestTime)
                continue;

            bestTime = seen;
            best = area;
        }

        return best;
    }
}

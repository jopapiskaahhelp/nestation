// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.DoAfter;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Item;
using Content.Shared.Prying.Components;
using Content.Shared.Prying.Systems;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    [Dependency] private PryingSystem _prying = default!;

    private bool TryHandleDeadDoor(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (comp.ZombieAware || comp.Mode != SurvivalMode.None || comp.Fear > 0.5f || now < comp.NextDoorCheck)
            return false;

        comp.NextDoorCheck = now + TimeSpan.FromSeconds(0.25f);

        if (!TryComp<NPCSteeringComponent>(uid, out var steering) || steering.Status != SteeringStatus.Moving)
            return false;

        var pos = _transform.GetWorldPosition(xform);
        var velocity = _physics.GetMapLinearVelocity(uid);
        var heading = velocity.LengthSquared() > 0.04f ? Vector2.Normalize(velocity) : Vector2.Zero;
        var coords = _transform.GetMapCoordinates(uid, xform);

        foreach (var door in _lookup.GetEntitiesInRange<DoorComponent>(coords, 1.8f, LookupFlags.Static))
        {
            var id = door.Owner;
            if (door.Comp.State != DoorState.Closed || _receiver.IsPowered(id) || IsBad(comp, id))
                continue;

            var delta = _transform.GetWorldPosition(id) - pos;
            if (delta.LengthSquared() < 0.01f || (heading != Vector2.Zero && Vector2.Dot(Vector2.Normalize(delta), heading) < 0.35f))
                continue;

            var tries = comp.DoorTries.GetValueOrDefault(id);
            if (tries >= 1)
            {
                MarkBad(comp, id, 300f);
                StopMoving(uid);

                if (comp.State == ResidentState.Travel)
                    GiveUpTravel(uid, comp, "door-locked");
                else
                    comp.State = ResidentState.Idle;

                return true;
            }

            comp.DoorTries[id] = tries + 1;
            comp.PryInterrupted = false;
            comp.PryToolSearched = false;
            comp.PryDoAfter = null;
            StartTask(uid, comp, ResidentTaskKind.Pry, id, "pry", 90f, now);
            return true;
        }

        return false;
    }

    private bool IsDoorClosed(EntityUid door) =>
        TryComp<DoorComponent>(door, out var d) && d.State == DoorState.Closed;

    private bool TryGetPryTool(EntityUid uid, out EntityUid tool)
    {
        foreach (var item in Carried(uid))
        {
            if (TryComp<PryingComponent>(item, out var prying) && prying.Enabled)
            {
                tool = item;
                return true;
            }
        }

        tool = default;
        return false;
    }

    private EntityUid? FindLooseCrowbar(EntityUid uid, ResidentComponent comp)
    {
        var coords = _transform.GetMapCoordinates(uid);
        EntityUid? best = null;
        var bestDist = 10f;

        foreach (var (item, prying) in _lookup.GetEntitiesInRange<PryingComponent>(coords, 10f, LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Uncontained))
        {
            if (!prying.Enabled || !HasComp<ItemComponent>(item) || _container.IsEntityInContainer(item) || IsBad(comp, item))
                continue;

            var dist = (_transform.GetWorldPosition(item) - coords.Position).Length();
            if (dist >= bestDist)
                continue;

            bestDist = dist;
            best = item;
        }

        return best;
    }

    private void PerformPry(EntityUid uid, ResidentComponent comp, EntityUid door, TimeSpan now)
    {
        if (comp.PryDoAfter is { } running)
        {
            var status = _doAfter.GetStatus(running);
            if (status == DoAfterStatus.Running)
            {
                comp.TaskDeadline = now + TimeSpan.FromSeconds(30);
                return;
            }

            comp.PryDoAfter = null;

            if (IsDoorClosed(door))
            {
                if (comp.PryInterrupted)
                {
                    comp.PryInterrupted = false;
                    comp.DoorTries[door] = 0;
                    Say(uid, comp, "pry-interrupted", force: true);
                    EndTask(uid, comp, false);
                    comp.PauseUntil = now + TimeSpan.FromSeconds(_random.NextFloat(6f, 12f));
                    return;
                }

                MarkBad(comp, door, 300f);
                EndTask(uid, comp, false);
                return;
            }

            Say(uid, comp, "pry-done", force: true);
            EndTask(uid, comp, true);
            return;
        }

        if (!IsDoorClosed(door) || _receiver.IsPowered(door))
        {
            EndTask(uid, comp, true);
            return;
        }

        var hasTool = TryGetPryTool(uid, out var tool);
        if (!hasTool && !comp.PryToolSearched)
        {
            comp.PryToolSearched = true;
            if (FindLooseCrowbar(uid, comp) is { } crowbar)
            {
                comp.PryResume = door;
                Say(uid, comp, "pry-tool-found", force: true);
                StartTask(uid, comp, ResidentTaskKind.Pickup, crowbar, "tool", 25f, now);
                return;
            }
        }

        FaceToward(uid, door);

        DoAfterId? id;
        bool started;
        if (hasTool)
        {
            if (TakeToHand(uid, tool))
                SetActiveHandOf(uid, tool);

            started = _prying.TryPry(door, uid, out id, tool);
        }
        else
        {
            started = _prying.TryPry(door, uid, out id);
        }

        if (!started || id == null)
        {
            MarkBad(comp, door, 300f);
            EndTask(uid, comp, false);
            return;
        }

        comp.PryDoAfter = id;
        comp.TaskDeadline = now + TimeSpan.FromSeconds(30);
        Say(uid, comp, hasTool ? "pry-crowbar" : "pry-hands", force: true);
    }

    private bool ResumePry(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (comp.PryResume is not { } door)
            return false;

        comp.PryResume = null;
        if (!Exists(door) || !IsDoorClosed(door) || _receiver.IsPowered(door))
            return false;

        comp.PryDoAfter = null;
        comp.PryInterrupted = false;
        StartTask(uid, comp, ResidentTaskKind.Pry, door, "pry", 90f, now);
        return true;
    }
}

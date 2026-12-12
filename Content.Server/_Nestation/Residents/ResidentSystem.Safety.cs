// Nestation New City CC BY-NC 3.0
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Humanoid;
using Content.Shared.Strip.Components;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private EntityUid? _lastStripper;

    private void OnBeforeStrip(Entity<TransformComponent> ent, ref BeforeStripEvent args)
    {
        _lastStripper = ent.Owner;
    }

    private void OnBeforeGettingStripped(Entity<ResidentComponent> ent, ref BeforeGettingStrippedEvent args)
    {
        var thief = _lastStripper;
        _lastStripper = null;

        var uid = ent.Owner;
        var comp = ent.Comp;
        if (args.Stealth || thief is not { } user || !CanReact(uid, user) || !HasComp<HumanoidProfileComponent>(user))
            return;

        var relation = Relate(comp, user);
        if (relation.Affinity >= 30f && _random.Prob(0.7f))
            return;

        var now = _timing.CurTime;
        relation.Affinity = Math.Max(-100f, relation.Affinity - 15f);
        comp.StripThief = user;
        comp.StripUntil = now + TimeSpan.FromSeconds(4);

        Say(uid, comp, "theft-stop", NameOf(user), force: true);

        if (comp.Courage >= 0.35f || comp.Traits.HasFlag(ResidentTrait.Aggressive))
            StartFight(uid, comp, user, now);
        else
            StartFlee(uid, comp, user, now);
    }

    private void HandleStrip(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (comp.StripThief is not { } thief)
            return;

        if (now > comp.StripUntil || !Exists(thief))
        {
            comp.StripThief = null;
            return;
        }

        if (!TryComp<DoAfterComponent>(thief, out var doAfters))
            return;

        foreach (var doAfter in doAfters.DoAfters.Values)
        {
            if (doAfter.Args.Target == uid && doAfter.Args.Event is StrippableDoAfterEvent && !doAfter.Cancelled && !doAfter.Completed)
                _doAfter.Cancel(doAfter.Id, doAfters);
        }
    }

    private void ForceStand(EntityUid uid, ResidentComponent comp)
    {
        comp.Seated = false;

        if (!TryComp<BuckleComponent>(uid, out var buckle) || buckle.BuckledTo == null)
            return;

        var entity = new Entity<BuckleComponent?>(uid, buckle);
        if (!_buckle.TryUnbuckle(entity, uid, false))
            _buckle.Unbuckle(entity, uid);
    }

    private void Watchdog(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (now >= comp.NextFailReset)
        {
            comp.NextFailReset = now + TimeSpan.FromMinutes(8);
            comp.FailedGoals.Clear();
            comp.DoorTries.Clear();
        }

        var pos = _transform.GetWorldPosition(xform);
        if (comp.WatchPos is not { } last || (last - pos).Length() >= 0.5f)
        {
            comp.WatchPos = pos;
            comp.WatchSince = TimeSpan.Zero;
            return;
        }

        if (comp.WatchSince == TimeSpan.Zero)
        {
            comp.WatchSince = now;
            return;
        }

        if (comp.HiddenIn != null || comp.Leaning || comp.Mode != SurvivalMode.None || comp.State == ResidentState.Fight
            || comp.State == ResidentState.Flee || comp.State == ResidentState.Observe || comp.State == ResidentState.Task
            || now < comp.PauseUntil || now < comp.EatUntil || now < comp.SmokingUntil)
            return;

        var deadline = comp.WatchSince + TimeSpan.FromSeconds(60);
        if (comp.Seated || comp.Poi != null || comp.Vendor != null)
            deadline = comp.DwellUntil + TimeSpan.FromSeconds(45);

        if (now < deadline)
            return;

        if (comp.Waypoint is { } stuckWaypoint)
            MarkBad(comp, stuckWaypoint, 60f);

        StopMoving(uid);
        ForceStand(uid, comp);
        ReleaseSpot(uid, comp);
        comp.State = ResidentState.Idle;
        comp.Goal = null;
        comp.Waypoint = null;
        comp.PendingWaypoint = null;
        comp.TaskKind = ResidentTaskKind.None;
        comp.TaskTarget = null;
        comp.LastPos = null;
        comp.StuckLevel = 0;
        comp.Detours = 0;
        comp.PauseUntil = now;
        comp.NextPlan = now;
        comp.NextThink = now;
        comp.WatchSince = TimeSpan.Zero;
        comp.WatchPos = null;
    }
}

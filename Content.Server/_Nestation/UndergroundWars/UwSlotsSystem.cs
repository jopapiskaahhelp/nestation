// Nestation New City CC BY-NC 3.0
using Content.Server.Station.Systems;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Station.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwSlotsSystem : EntitySystem
{
    private static readonly TimeSpan SlotsInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BalanceInterval = TimeSpan.FromSeconds(10);

    private static readonly (string Class, int Limit)[] Classes =
    {
        ("Engineer", 3),
        ("Medic", 3),
        ("Miner", 5),
        ("Legionnaire", 3),
    };

    [Dependency] private ServerStationJobsSystem _jobs = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private UwRoundSystem _round = default!;

    private readonly Dictionary<string, int> _alive = new();
    private TimeSpan _nextSlots;
    private TimeSpan _nextBalance;
    private int _deep;
    private int _surface;

    public UwTeam Blocked { get; private set; }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _nextSlots)
            return;

        _nextSlots = now + SlotsInterval;
        CountPlayers();

        if (now >= _nextBalance)
        {
            _nextBalance = now + BalanceInterval;
            Blocked = _deep - _surface >= 2 ? UwTeam.Deep : _surface - _deep >= 2 ? UwTeam.Surface : UwTeam.None;
        }

        var stations = EntityQueryEnumerator<StationJobsComponent>();
        while (stations.MoveNext(out var station, out _))
        {
            ApplySlots(station);
        }
    }

    private void CountPlayers()
    {
        _alive.Clear();
        _deep = 0;
        _surface = 0;

        var query = EntityQueryEnumerator<UwClassComponent, MobStateComponent, ActorComponent>();
        while (query.MoveNext(out var uid, out var cls, out var state, out _))
        {
            if (!_mobState.IsAlive(uid, state))
                continue;

            _alive[cls.JobId] = _alive.GetValueOrDefault(cls.JobId) + 1;

            if (UwJobs.TeamOf(cls.JobId) == UwTeam.Deep)
                _deep++;
            else
                _surface++;
        }
    }

    private void ApplySlots(EntityUid station)
    {
        foreach (var team in new[] { UwTeam.Deep, UwTeam.Surface })
        {
            var prefix = team == UwTeam.Deep ? UwJobs.DeepPrefix : UwJobs.SurfacePrefix;

            foreach (var (cls, limit) in Classes)
            {
                var id = prefix + cls;
                if (!_jobs.TryGetJobSlot(station, id, out var current))
                    continue;

                int? wanted;
                if (team == Blocked)
                    wanted = 0;
                else if (_round.Phase != UwPhase.Capture && team != _round.Attacker)
                    wanted = Math.Max(0, limit - _alive.GetValueOrDefault(id));
                else
                    wanted = null;

                if (wanted == null)
                {
                    if (current != null)
                        _jobs.MakeJobUnlimited(station, id);
                }
                else if (current != wanted)
                {
                    _jobs.TrySetJobSlot(station, id, wanted.Value);
                }
            }
        }
    }

    public void NotifyDenied(ICommonSession player, string jobId)
    {
        var team = UwJobs.TeamOf(jobId);
        if (team == UwTeam.None)
            return;

        var reason = team == Blocked ? UwDenyReason.Autobalance : UwDenyReason.ClassLimit;
        RaiseNetworkEvent(new UwJoinDeniedEvent(reason), player);
    }
}

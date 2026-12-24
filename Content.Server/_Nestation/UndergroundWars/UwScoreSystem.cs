// Nestation New City CC BY-NC 3.0
using System.Linq;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Events;
using Content.Shared.Mobs;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwScoreSystem : EntitySystem
{
    private static readonly TimeSpan CreditTime = TimeSpan.FromSeconds(30);

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private UwTeamSystem _team = default!;

    private readonly Dictionary<NetUserId, UwScoreRow> _scores = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<UwClassComponent, PlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<UwClassComponent, DamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<UwClassComponent, MobStateChangedEvent>(OnMobState);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevel);
        SubscribeLocalEvent<RoundStartingEvent>(_ => RaiseNetworkEvent(new UwScoreboardEvent()));
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _scores.Clear());
    }

    public int Kills(NetUserId? user)
    {
        return user is { } id && _scores.TryGetValue(id, out var row) ? row.Kills : 0;
    }

    private void OnAttached(Entity<UwClassComponent> ent, ref PlayerAttachedEvent args)
    {
        ent.Comp.User = args.Player.UserId;

        if (!_scores.TryGetValue(args.Player.UserId, out var row))
            _scores[args.Player.UserId] = row = new UwScoreRow();

        row.Name = Name(ent);
        row.Team = _team.GetTeam(ent);
    }

    private void OnDamage(Entity<UwClassComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || Enemy(ent, args.Origin) is not { } attacker)
            return;

        ent.Comp.LastAttacker = attacker;
        ent.Comp.LastHit = _timing.CurTime;
    }

    private void OnMobState(Entity<UwClassComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.OldMobState != MobState.Alive || args.NewMobState == MobState.Alive)
            return;

        var killer = Enemy(ent, args.Origin);
        if (killer == null && _timing.CurTime - ent.Comp.LastHit < CreditTime)
            killer = ent.Comp.LastAttacker;

        ent.Comp.LastAttacker = null;

        if (killer is { } id && _scores.TryGetValue(id, out var row))
            row.Kills++;
    }

    private NetUserId? Enemy(EntityUid victim, EntityUid? origin)
    {
        if (origin is not { } source || !TryComp<UwClassComponent>(source, out var comp))
            return null;

        return _team.GetTeam(source) == _team.GetTeam(victim) ? null : comp.User;
    }

    private void OnRunLevel(GameRunLevelChangedEvent args)
    {
        if (args.New != GameRunLevel.PostRound || _scores.Count == 0)
            return;

        RaiseNetworkEvent(new UwScoreboardEvent
        {
            Rows = _scores.Values.OrderByDescending(row => row.Kills).ToList(),
        });
    }
}

// Nestation New City CC BY-NC 3.0
using Content.Server.Chat.Managers;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

[ByRefEvent]
public record struct UwGateBreachedEvent(UwTeam Attacker, bool Handled = false);

public sealed partial class UwSiegeSystem : EntitySystem
{
    private static readonly TimeSpan SiegeTime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan BreachDelay = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan BlackDelay = TimeSpan.FromSeconds(4);

    [Dependency] private UwSoundSystem _sound = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private UwRoundSystem _round = default!;
    [Dependency] private UwTeamSystem _team = default!;
    [Dependency] private UwJuggernautSystem _juggernaut = default!;
    [Dependency] private UwEliteSystem _elite = default!;

    private string _breachText = string.Empty;
    private TimeSpan? _outroAt;
    private TimeSpan? _moveAt;
    private TimeSpan? _startAt;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<UwGateBreachedEvent>(OnBreach);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _outroAt = null;
            _moveAt = null;
            _startAt = null;
        });
    }

    private void OnBreach(ref UwGateBreachedEvent ev)
    {
        var stage = ev.Attacker == UwTeam.Deep ? UwStage.Surface : UwStage.Throne;
        if (Missing(stage) is { } missing)
        {
            var error = $"Underground Wars: stage {stage} is not mapped, missing {missing}. The round ends as before.";
            Log.Error(error);
            _chat.SendAdminAlert(error);
            return;
        }

        ev.Handled = true;
        _breachText = ev.Attacker == UwTeam.Deep ? "uw-outro-deep-breach" : "uw-outro-surface-breach";
        _outroAt = _timing.CurTime + BreachDelay;
        _round.BeginTransition(stage, SiegeTime);
    }

    private string? Missing(UwStage stage)
    {
        if (Spawns(stage, UwTeam.Deep, 1).Count == 0)
            return "Deep spawn 1";

        if (Spawns(stage, UwTeam.Surface, 1).Count == 0)
            return "Surface spawn 1";

        if (!HasFlag(stage, 1))
            return "first flag";

        if (stage == UwStage.Surface && !HasFlag(stage, 2))
            return "second flag";

        if (stage != UwStage.Throne)
            return null;

        if (!EntityQueryEnumerator<UwKingComponent>().MoveNext(out _, out _))
            return "king";

        return EntityQueryEnumerator<UwKingDoorComponent>().MoveNext(out _, out _) ? null : "king door";
    }

    private bool HasFlag(UwStage stage, int order)
    {
        var query = EntityQueryEnumerator<UwFlagComponent>();
        while (query.MoveNext(out _, out var flag))
        {
            if (flag.Stage == stage && flag.Order == order)
                return true;
        }

        return false;
    }

    public List<EntityCoordinates> Spawns(UwStage stage, UwTeam team, int step)
    {
        var exact = new List<EntityCoordinates>();
        var first = new List<EntityCoordinates>();
        var query = EntityQueryEnumerator<UwStageSpawnComponent, TransformComponent>();
        while (query.MoveNext(out _, out var spawn, out var xform))
        {
            if (spawn.Stage != stage || spawn.Team != team)
                continue;

            if (spawn.Step == step)
                exact.Add(xform.Coordinates);

            if (spawn.Step == 1)
                first.Add(xform.Coordinates);
        }

        return exact.Count > 0 ? exact : first;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_round.Phase == UwPhase.Transition)
            UpdateTransition(_timing.CurTime);
        else if (_round.Phase == UwPhase.Siege)
            UpdateSiege();
    }

    private void UpdateTransition(TimeSpan now)
    {
        if (now >= _outroAt)
        {
            _outroAt = null;
            var outro = new UwOutroEvent { Texts = new[] { _breachText }, ShowLosses = false };
            RaiseNetworkEvent(outro);
            _sound.Music(_breachText, false);
            _moveAt = now + BlackDelay;
            _startAt = now + TimeSpan.FromSeconds(outro.Duration);
        }

        if (now >= _moveAt)
        {
            _moveAt = null;
            Prepare();
        }

        if (now >= _startAt)
        {
            _startAt = null;
            Start();
        }
    }

    private void Prepare()
    {
        _elite.RemoveGuards();
        _juggernaut.RevertAll();

        var flags = EntityQueryEnumerator<UwFlagComponent>();
        while (flags.MoveNext(out var uid, out var flag))
        {
            if (flag.Stage != _round.Stage)
                continue;

            flag.OwnerTeam = UwTeam.Deep;
            flag.Actor = UwTeam.None;
            flag.State = UwFlagState.Raised;
            flag.Locked = true;
            Dirty(uid, flag);
        }

        var moves = new List<(EntityUid, EntityCoordinates)>();
        var mobs = EntityQueryEnumerator<UwClassComponent>();
        while (mobs.MoveNext(out var uid, out _))
        {
            var team = _team.GetTeam(uid);
            if (team == UwTeam.None || _mobState.IsDead(uid))
                continue;

            moves.Add((uid, _random.Pick(Spawns(_round.Stage, team, 1))));
        }

        foreach (var (uid, coordinates) in moves)
        {
            _transform.SetCoordinates(uid, coordinates);
            _transform.AttachToGridOrMap(uid);
        }
    }

    private void Start()
    {
        _round.BeginSiege(SiegeTime);
        _sound.Global("siege_horn");
        Unlock(1);

        var key = _round.Stage == UwStage.Surface ? "uw-siege-start-surface" : "uw-siege-start-throne";
        _chat.DispatchServerAnnouncement(Loc.GetString(key));

        if (_round.Stage == UwStage.Throne)
            _juggernaut.Request(UwTeam.Surface);
    }

    private void Unlock(int order)
    {
        var query = EntityQueryEnumerator<UwFlagComponent>();
        while (query.MoveNext(out var uid, out var flag))
        {
            if (flag.Stage != _round.Stage || flag.Order != order)
                continue;

            flag.Locked = false;
            Dirty(uid, flag);
        }
    }

    private void UpdateSiege()
    {
        var captured = 0;
        var query = EntityQueryEnumerator<UwFlagComponent>();
        while (query.MoveNext(out var uid, out var flag))
        {
            if (flag.Stage != _round.Stage
                || flag.Locked
                || flag.State != UwFlagState.Raised
                || flag.OwnerTeam != UwTeam.Surface)
                continue;

            flag.Locked = true;
            Dirty(uid, flag);
            captured = flag.Order;
            break;
        }

        if (captured == 2)
        {
            _round.Finish("uw-outro-surface-retake-1", "uw-outro-surface-retake-2");
            return;
        }

        if (captured == 1)
            FirstCaptured();

        if (_round.TimeLeft > 0f)
            return;

        if (_round.Stage == UwStage.Surface)
            _round.Finish("uw-outro-surface-fail-1", "uw-outro-surface-fail-2");
        else
            _round.Finish("uw-outro-king-held", "uw-outro-king-peace");
    }

    private void FirstCaptured()
    {
        _round.Advance();

        if (_round.Stage == UwStage.Throne)
        {
            _chat.DispatchServerAnnouncement(Loc.GetString("uw-siege-throne-flag"));
            return;
        }

        Unlock(2);
        _chat.DispatchServerAnnouncement(Loc.GetString("uw-siege-surface-flag"));
        _juggernaut.Request(UwTeam.Surface);

        var spawns = Spawns(_round.Stage, UwTeam.Deep, 2);
        _elite.SpawnGuard(UwTeam.Deep, UwTeam.Surface, _random.Pick(spawns));
    }
}

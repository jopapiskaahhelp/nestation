// Nestation New City CC BY-NC 3.0
using Content.Server.Chat.Managers;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.GameTicking;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwRoundSystem : EntitySystem
{
    private static readonly TimeSpan HudInterval = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan HoldOutroDelay = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan BreachOutroDelay = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan DefenseTime = TimeSpan.FromMinutes(5);

    [Dependency] private UwSoundSystem _sound = default!;
    [Dependency] private UwScoreSystem _score = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private UwCaptureSystem _capture = default!;
    [Dependency] private UwTeamSystem _team = default!;

    private TimeSpan _nextHud;
    private TimeSpan _defenseEnd;
    private float _timeLeft;

    public UwPhase Phase { get; private set; }
    public UwTeam Attacker { get; private set; }
    public UwStage Stage { get; private set; }
    public int Step { get; private set; }
    public bool KingExposed { get; private set; }

    public float TimeLeft => Remaining(_timing.CurTime);

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<UwPointsLockedEvent>(OnLocked);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Reset());
    }

    private void Reset()
    {
        Phase = UwPhase.Capture;
        Attacker = UwTeam.None;
        Stage = UwStage.None;
        Step = 0;
        KingExposed = false;
        _defenseEnd = TimeSpan.Zero;
        _timeLeft = 0f;
    }

    private void OnLocked(ref UwPointsLockedEvent ev)
    {
        Phase = UwPhase.Assault;
        Attacker = ev.Attacker;
        _defenseEnd = _timing.CurTime + DefenseTime;
        _timeLeft = (float) DefenseTime.TotalSeconds;

        _chat.DispatchServerAnnouncement(
            Loc.GetString("uw-assault-start", ("team", TeamName(ev.Attacker)), ("score", UwCaptureSystem.WinScore)),
            UwColors.Of(ev.Attacker));

        SendHud();
    }

    public void AttackersWin()
    {
        if (Phase != UwPhase.Assault)
            return;

        var ev = new UwGateBreachedEvent(Attacker);
        RaiseLocalEvent(ref ev);
        if (ev.Handled)
            return;

        var side = Attacker == UwTeam.Deep ? "deep" : "surface";
        End(Loc.GetString("uw-round-end-attackers", ("team", TeamName(Attacker))), true, $"uw-outro-{side}-breach");
    }

    public void BeginTransition(UwStage stage, TimeSpan duration)
    {
        Phase = UwPhase.Transition;
        Stage = stage;
        Step = 1;
        Attacker = UwTeam.Surface;
        KingExposed = false;
        _timeLeft = (float) duration.TotalSeconds;
        SendHud();
    }

    public void BeginSiege(TimeSpan duration)
    {
        if (Phase != UwPhase.Transition)
            return;

        Phase = UwPhase.Siege;
        _defenseEnd = _timing.CurTime + duration;
        SendHud();
    }

    public void Advance()
    {
        Step = 2;
        SendHud();
    }

    public void ExposeKing()
    {
        KingExposed = true;
        SendHud();
    }

    public void Finish(params string[] texts)
    {
        if (Phase != UwPhase.Siege)
            return;

        var text = Loc.GetString(texts[0]);
        _chat.DispatchServerAnnouncement(text);
        End(text, false, texts);
    }

    private void End(string text, bool breach, params string[] texts)
    {
        _timeLeft = Remaining(_timing.CurTime);
        Phase = UwPhase.Ended;
        SendHud();

        var round = _ticker.RoundId;
        Timer.Spawn(breach ? BreachOutroDelay : HoldOutroDelay, () =>
        {
            if (_ticker.RunLevel != GameRunLevel.InRound || _ticker.RoundId != round)
                return;

            var outro = new UwOutroEvent
            {
                Texts = texts,
                ShowLosses = true,
                DeepLosses = _score.Losses(UwTeam.Deep),
                SurfaceLosses = _score.Losses(UwTeam.Surface),
            };
            RaiseNetworkEvent(outro);
            _sound.Music(texts[0], true);

            Timer.Spawn(TimeSpan.FromSeconds(outro.Duration), () =>
            {
                if (_ticker.RunLevel == GameRunLevel.InRound && _ticker.RoundId == round)
                    _ticker.EndRound(text);
            });
        });
    }

    private float Remaining(TimeSpan now)
    {
        return MathF.Max(0f, (float) (_defenseEnd - now).TotalSeconds);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        if (Phase == UwPhase.Assault && now >= _defenseEnd)
        {
            var text = Loc.GetString("uw-round-end-defenders", ("team", TeamName(UwJobs.Opposite(Attacker))));
            _chat.DispatchServerAnnouncement(text, UwColors.Of(UwJobs.Opposite(Attacker)));
            var side = UwJobs.Opposite(Attacker) == UwTeam.Deep ? "deep" : "surface";
            End(text, false, $"uw-outro-{side}-hold");
        }

        if (now < _nextHud)
            return;

        _nextHud = now + HudInterval;
        SendHud();
    }

    private void SendHud()
    {
        var now = _timing.CurTime;
        var flags = new List<UwHudFlag>();

        var query = EntityQueryEnumerator<UwFlagComponent>();
        while (query.MoveNext(out _, out var flag))
        {
            if (flag.Stage != Stage)
                continue;

            var progress = flag.State switch
            {
                UwFlagState.Raised => 1f,
                UwFlagState.Down => 0f,
                _ => Progress(flag, now),
            };

            flags.Add(new UwHudFlag(flag.Point, flag.OwnerTeam, flag.Actor, flag.State, progress));
        }

        if (flags.Count == 0)
            return;

        if (Stage == UwStage.None)
            flags.Sort((a, b) => string.CompareOrdinal(a.Point, b.Point));
        else
            flags.Sort((a, b) => string.CompareOrdinal(b.Point, a.Point));

        foreach (var session in _players.Sessions)
        {
            if (session.Status != SessionStatus.InGame)
                continue;

            var team = session.AttachedEntity is { } mob ? _team.GetTeam(mob) : UwTeam.None;
            var ev = new UwHudStateEvent(
                Phase,
                team,
                Attacker,
                Math.Min(_capture.DeepScore, UwCaptureSystem.WinScore),
                Math.Min(_capture.SurfaceScore, UwCaptureSystem.WinScore),
                UwCaptureSystem.WinScore,
                flags,
                Phase is UwPhase.Assault or UwPhase.Siege ? Remaining(now) : _timeLeft)
            {
                Stage = Stage,
                Step = Step,
                KingExposed = KingExposed,
            };

            RaiseNetworkEvent(ev, session);
        }
    }

    private static float Progress(UwFlagComponent flag, TimeSpan now)
    {
        var total = (flag.StateEnd - flag.StateStart).TotalSeconds;
        if (total <= 0)
            return 1f;

        return (float) Math.Clamp((now - flag.StateStart).TotalSeconds / total, 0.0, 1.0);
    }

    private string TeamName(UwTeam team)
    {
        return Loc.GetString(team == UwTeam.Deep ? "uw-team-deep" : "uw-team-surface");
    }
}

// Nestation New City CC BY-NC 3.0
using Content.Server.Chat.Managers;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.GameTicking;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

[ByRefEvent]
public readonly record struct UwPointsLockedEvent(UwTeam Attacker);

public sealed class UwCaptureSystem : EntitySystem
{
    public const int WinScore = 900;

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IChatManager _chat = default!;

    private TimeSpan _next;

    public int DeepScore { get; private set; }
    public int SurfaceScore { get; private set; }
    public bool Locked { get; private set; }
    public UwTeam Attacker { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Reset());
    }

    private void Reset()
    {
        DeepScore = 0;
        SurfaceScore = 0;
        Locked = false;
        Attacker = UwTeam.None;
        _next = TimeSpan.Zero;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (Locked)
            return;

        var now = _timing.CurTime;
        if (now < _next)
            return;

        var count = 0;
        var deep = 0;
        var surface = 0;

        var query = EntityQueryEnumerator<UwFlagComponent>();
        while (query.MoveNext(out _, out var flag))
        {
            count++;

            if (flag.State != UwFlagState.Raised)
                continue;

            if (flag.Owner == UwTeam.Deep)
                deep++;
            else if (flag.Owner == UwTeam.Surface)
                surface++;
        }

        if (count < 2)
            return;

        _next = now + Tick;
        DeepScore += deep;
        SurfaceScore += surface;

        var deepDone = DeepScore >= WinScore;
        var surfaceDone = SurfaceScore >= WinScore;
        if (!deepDone && !surfaceDone)
            return;

        UwTeam winner;
        if (deepDone && surfaceDone)
        {
            if (DeepScore == SurfaceScore)
                return;

            winner = DeepScore > SurfaceScore ? UwTeam.Deep : UwTeam.Surface;
        }
        else
        {
            winner = deepDone ? UwTeam.Deep : UwTeam.Surface;
        }

        Lock(winner);
    }

    private void Lock(UwTeam winner)
    {
        Locked = true;
        Attacker = winner;
        DeepScore = Math.Min(DeepScore, WinScore);
        SurfaceScore = Math.Min(SurfaceScore, WinScore);

        var flags = EntityQueryEnumerator<UwFlagComponent>();
        while (flags.MoveNext(out var uid, out var flag))
        {
            flag.Locked = true;
            Dirty(uid, flag);
        }

        var ev = new UwPointsLockedEvent(winner);
        RaiseLocalEvent(ref ev);
    }
}

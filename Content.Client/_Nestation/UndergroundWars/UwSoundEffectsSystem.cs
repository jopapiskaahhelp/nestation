// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.GameTicking;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwSoundEffectsSystem : EntitySystem
{
    private const int LastSeconds = 30;

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    private TimeSpan _end;
    private int _lastTick;
    private int _lastWarning;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<UwHudStateEvent>(OnState);
        SubscribeNetworkEvent<UwBoundaryEvent>(OnBoundary);
        SubscribeNetworkEvent<RoundRestartCleanupEvent>(_ => Reset());
    }

    private void OnState(UwHudStateEvent ev)
    {
        var timed = ev.Phase is UwPhase.Assault or UwPhase.Siege;
        _end = timed ? _timing.RealTime + TimeSpan.FromSeconds(ev.TimeLeft) : TimeSpan.Zero;
    }

    private void OnBoundary(UwBoundaryEvent ev)
    {
        var second = (int) MathF.Ceiling(ev.TimeLeft);
        if (second > 0 && second != _lastWarning)
            Play("boundary_warn");

        _lastWarning = second;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_end == TimeSpan.Zero || !_timing.IsFirstTimePredicted)
            return;

        var second = (int) Math.Ceiling((_end - _timing.RealTime).TotalSeconds);
        if (second <= 0 || second > LastSeconds || second == _lastTick)
            return;

        _lastTick = second;
        Play("timer_tick");
    }

    private void Play(string name)
    {
        _audio.PlayGlobal(UwSounds.Of(name), Filter.Local(), false);
    }

    private void Reset()
    {
        _end = TimeSpan.Zero;
        _lastTick = 0;
        _lastWarning = 0;
    }
}

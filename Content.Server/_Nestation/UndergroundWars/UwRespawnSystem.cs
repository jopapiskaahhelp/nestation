// Nestation New City CC BY-NC 3.0
using Content.Server.GameTicking;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Ghost.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwRespawnSystem : EntitySystem
{
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(10);

    [Dependency] private ServerGameTicker _ticker = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<UwRespawnRequestEvent>(OnRequest);
    }

    private void OnRequest(UwRespawnRequestEvent msg, EntitySessionEventArgs args)
    {
        var flags = EntityQueryEnumerator<UwFlagComponent>();
        if (!flags.MoveNext(out _, out _))
            return;

        var session = args.SenderSession;
        if (session.AttachedEntity is not { } entity || !TryComp<GhostComponent>(entity, out var ghost))
            return;

        if (_timing.RealTime - ghost.TimeOfDeath < Delay)
            return;

        _ticker.Respawn(session);
    }
}

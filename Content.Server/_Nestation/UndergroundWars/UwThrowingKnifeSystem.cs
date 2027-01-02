// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Throwing;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwThrowingKnifeSystem : EntitySystem
{
    [Dependency] private UwSoundSystem _sound = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ThrowingSystem _throwing = default!;

    private readonly Dictionary<EntityUid, TimeSpan> _next = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<UwThrowKnifeEvent>(OnThrow);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _next.Clear());
    }

    private void OnThrow(UwThrowKnifeEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user
            || !TryGetEntity(msg.Knife, out var knife)
            || _hands.GetActiveItem(user) != knife
            || !TryComp<UwThrowingKnifeComponent>(knife, out var comp))
            return;

        if (!_combat.IsInCombatMode(user) || !_blocker.CanInteract(user, null) || !_blocker.CanAttack(user))
            return;

        var now = _timing.CurTime;
        if (_next.TryGetValue(user, out var next) && now < next)
            return;

        var xform = Transform(user);
        var delta = msg.Target - _transform.GetWorldPosition(xform);
        if (!float.IsFinite(delta.X) || !float.IsFinite(delta.Y) || delta.LengthSquared() < 0.01f)
            return;

        if (delta.Length() > comp.Range)
            delta = Vector2.Normalize(delta) * comp.Range;

        if (!_hands.TryDrop(user, knife.Value))
            return;

        _next[user] = now + TimeSpan.FromSeconds(comp.Cooldown);
        _throwing.TryThrow(knife.Value, delta, comp.Speed, user);
        _sound.At("knife_throw", user, 12f);
    }
}

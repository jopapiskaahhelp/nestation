// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwThrowingKnifeSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    private bool _held;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_timing.IsFirstTimePredicted)
            return;

        var down = _inputSystem.CmdStates.GetState(EngineKeyFunctions.UseSecondary) == BoundKeyState.Down;
        var pressed = down && !_held;
        _held = down;

        if (!pressed
            || _player.LocalEntity is not { } user
            || !_combat.IsInCombatMode(user)
            || _hands.GetActiveItem(user) is not { } knife
            || !HasComp<UwThrowingKnifeComponent>(knife))
            return;

        var mouse = _eye.PixelToMap(_input.MouseScreenPosition);
        if (mouse.MapId == MapId.Nullspace)
            return;

        RaiseNetworkEvent(new UwThrowKnifeEvent(GetNetEntity(knife), mouse.Position));
    }
}

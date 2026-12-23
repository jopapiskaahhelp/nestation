// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Ghost.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwRespawnSystem : EntitySystem
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(10);

    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private UwHudSystem _hud = default!;

    private PanelContainer? _panel;
    private Label? _label;
    private Button? _button;
    private EntityUid? _ghost;
    private TimeSpan _since;

    public override void Initialize()
    {
        base.Initialize();

        _label = new Label { HorizontalAlignment = Control.HAlignment.Center };
        _button = new Button { Text = Loc.GetString("uw-respawn-button"), MinSize = new System.Numerics.Vector2(160, 32) };
        _button.OnPressed += _ => RaiseNetworkEvent(new UwRespawnRequestEvent());

        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
        box.AddChild(_label);
        box.AddChild(_button);

        _panel = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#0b0c0f").WithAlpha(0.8f) },
            HorizontalAlignment = Control.HAlignment.Center,
            VerticalAlignment = Control.VAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 150),
            Visible = false,
        };
        _panel.AddChild(box);
        _ui.WindowRoot.AddChild(_panel);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _panel?.Orphan();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_panel == null || _label == null || _button == null)
            return;

        if (!_hud.Active
            || _player.LocalEntity is not { } entity
            || !HasComp<GhostComponent>(entity))
        {
            _panel.Visible = false;
            return;
        }

        if (_ghost != entity)
        {
            _ghost = entity;
            _since = _timing.RealTime;
        }

        var left = (int) Math.Ceiling((Delay - (_timing.RealTime - _since)).TotalSeconds);

        _panel.Visible = true;
        _button.Disabled = left > 0;
        _label.Text = left > 0
            ? Loc.GetString("uw-respawn-wait", ("seconds", left))
            : Loc.GetString("uw-respawn-ready");
    }
}

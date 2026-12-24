// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwScoreboardSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _ui = default!;

    private DefaultWindow? _window;
    private Button? _button;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<UwScoreboardEvent>(OnScores);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        Clear();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_button?.Parent is { } parent && _button.GetPositionInParent() != parent.ChildCount - 1)
            _button.SetPositionLast();
    }

    private void Clear()
    {
        _window?.Close();
        _button?.Orphan();
        _window = null;
        _button = null;
    }

    private void OnScores(UwScoreboardEvent ev)
    {
        Clear();

        if (ev.Rows.Count == 0)
            return;

        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        for (var i = 0; i < ev.Rows.Count; i++)
        {
            var row = ev.Rows[i];
            var team = Loc.GetString(row.Team == UwTeam.Deep ? "uw-team-deep" : "uw-team-surface");
            list.AddChild(new Label
            {
                Text = Loc.GetString("uw-score-row", ("place", i + 1), ("name", row.Name), ("team", team), ("kills", row.Kills)),
                FontColorOverride = UwColors.Of(row.Team),
            });
        }

        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true };
        scroll.AddChild(list);

        var window = new DefaultWindow
        {
            Title = Loc.GetString("uw-score-title"),
            MinSize = new Vector2(380, 320),
            SetSize = new Vector2(420, 440),
        };
        window.Contents.AddChild(scroll);
        _window = window;

        _button = new Button { Text = Loc.GetString("uw-score-title") };
        _button.OnPressed += _ =>
        {
            if (window.IsOpen)
                window.Close();
            else
                window.OpenCentered();
        };

        _ui.StateRoot.AddChild(_button);
        LayoutContainer.SetAnchorPreset(_button, LayoutContainer.LayoutPreset.CenterLeft);
        LayoutContainer.SetGrowVertical(_button, LayoutContainer.GrowDirection.Both);
        LayoutContainer.SetMarginLeft(_button, 10f);

        window.OpenCenteredLeft();
    }
}

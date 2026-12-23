// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Localization;

namespace Content.Client._Nestation.UndergroundWars;

public sealed class UwNoticeSystem : EntitySystem
{
    private DefaultWindow? _window;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<UwJoinDeniedEvent>(OnDenied);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _window?.Close();
    }

    private void OnDenied(UwJoinDeniedEvent ev)
    {
        _window?.Close();

        var title = ev.Reason == UwDenyReason.Autobalance ? "uw-notice-autobalance-title" : "uw-notice-limit-title";
        var text = ev.Reason == UwDenyReason.Autobalance ? "uw-notice-autobalance-text" : "uw-notice-limit-text";

        var window = new DefaultWindow { Title = Loc.GetString(title), MinSize = new System.Numerics.Vector2(340, 120) };
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 10 };
        box.AddChild(new Label { Text = Loc.GetString(text), HorizontalAlignment = Control.HAlignment.Center });

        var ok = new Button { Text = Loc.GetString("uw-notice-ok"), HorizontalAlignment = Control.HAlignment.Center };
        ok.OnPressed += _ => window.Close();
        box.AddChild(ok);

        window.Contents.AddChild(box);
        window.OnClose += () => _window = null;
        _window = window;
        window.OpenCentered();
    }
}

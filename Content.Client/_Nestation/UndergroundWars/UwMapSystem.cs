// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;

namespace Content.Client._Nestation.UndergroundWars;

public sealed class UwMapSystem : EntitySystem
{
    private UwMapWindow? _window;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<UwMapOpenEvent>(OnOpen);
        SubscribeNetworkEvent<UwMapLayoutEvent>(ev => _window?.Map.SetLayout(ev.Layout));
        SubscribeNetworkEvent<UwMapUpdateEvent>(ev => _window?.Map.SetState(ev.Self, ev.Points));
        SubscribeNetworkEvent<UwMapCloseEvent>(_ => CloseWindow(false));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CloseWindow(false);
    }

    private void OnOpen(UwMapOpenEvent ev)
    {
        CloseWindow(false);

        var window = new UwMapWindow();
        window.Map.SetLayout(ev.Layout);
        window.OnClose += OnWindowClosed;

        _window = window;
        window.OpenCenteredLeft();
    }

    private void OnWindowClosed()
    {
        _window = null;
        RaiseNetworkEvent(new UwMapClosedEvent());
    }

    private void CloseWindow(bool notifyServer)
    {
        if (_window == null)
            return;

        var window = _window;
        _window = null;

        window.OnClose -= OnWindowClosed;
        window.Close();

        if (notifyServer)
            RaiseNetworkEvent(new UwMapClosedEvent());
    }
}

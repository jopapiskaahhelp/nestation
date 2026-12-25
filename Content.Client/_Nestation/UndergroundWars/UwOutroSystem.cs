// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwOutroSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _ui = default!;

    private UwOutroControl? _control;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<UwOutroEvent>(OnOutro);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        Clear();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_control is { Done: true })
            Clear();
    }

    private void Clear()
    {
        _control?.Orphan();
        _control = null;
    }

    private void OnOutro(UwOutroEvent ev)
    {
        Clear();
        _control = new UwOutroControl(ev);
        _ui.PopupRoot.AddChild(_control);
        LayoutContainer.SetAnchorPreset(_control, LayoutContainer.LayoutPreset.Wide);
    }
}

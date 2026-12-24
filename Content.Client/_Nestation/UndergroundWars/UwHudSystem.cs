// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.Graphics;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwHudSystem : EntitySystem
{
    private static readonly SoundSpecifier ObjectiveSound =
        new SoundPathSpecifier("/Audio/_Nestation/UndergroundWars/objective_complete.ogg");

    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    private UwHudOverlay _overlay = default!;

    public bool Active => _overlay.IsActive;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new UwHudOverlay();
        _overlays.AddOverlay(_overlay);

        SubscribeNetworkEvent<UwHudStateEvent>(OnState);
    }

    private void OnState(UwHudStateEvent ev)
    {
        if (_overlay.SetState(ev))
            _audio.PlayGlobal(ObjectiveSound, Filter.Local(), false);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_overlay);
    }
}

// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Hands.EntitySystems;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwFlamethrowerOverlay : Overlay
{
    private const float Width = 90f;
    private const float Height = 10f;
    private const float Below = 46f;

    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _player = default!;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public UwFlamethrowerOverlay()
    {
        IoCManager.InjectDependencies(this);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.ViewportControl == null
            || _player.LocalEntity is not { } user
            || _entities.System<SharedHandsSystem>().GetActiveItem(user) is not { } held
            || !_entities.TryGetComponent<UwFlamethrowerComponent>(held, out var flamer)
            || !_entities.TryGetComponent<TransformComponent>(user, out var xform)
            || xform.MapID != args.MapId)
            return;

        var scale = (args.ViewportControl as Control)?.UIScale ?? 1f;
        var world = _entities.System<SharedTransformSystem>().GetWorldPosition(xform);
        var center = args.ViewportControl.WorldToScreen(world) + new Vector2(0f, Below * scale);
        var half = new Vector2(Width, Height) * scale / 2f;
        var box = new UIBox2(center - half, center + half);
        var fuel = Math.Clamp(flamer.Fuel, 0f, 1f);
        var color = flamer.Empty || fuel < 0.2f ? Color.FromHex("#e0412f") : Color.FromHex("#f0952b");

        var handle = args.ScreenHandle;
        handle.DrawRect(box, Color.Black.WithAlpha(0.75f));
        handle.DrawRect(new UIBox2(box.Left, box.Top, box.Left + box.Width * fuel, box.Bottom), color);
        handle.DrawRect(box, Color.White.WithAlpha(0.8f), false);
    }
}

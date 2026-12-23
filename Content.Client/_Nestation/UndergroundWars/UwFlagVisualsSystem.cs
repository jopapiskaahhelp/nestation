// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwFlagVisualsSystem : EntitySystem
{
    private const float MinScaleY = 0.14f;
    private const float MinScaleX = 0.55f;
    private const float TopCenter = 24f;
    private const float BottomCenter = -30f;
    private const float PixelsPerTile = 32f;

    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<UwFlagComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var flag, out var sprite))
        {
            var t = Progress(flag, now);
            var rise = flag.State switch
            {
                UwFlagState.Down => 0f,
                UwFlagState.Raising => t,
                UwFlagState.Raised => 1f,
                _ => 1f - t,
            };

            var e = rise * rise * (3f - 2f * rise);
            var scaleY = MinScaleY + (1f - MinScaleY) * e;
            var scaleX = MinScaleX + (1f - MinScaleX) * e;
            var center = BottomCenter + (TopCenter - BottomCenter) * e;
            var offsetY = (center - TopCenter * scaleY) / PixelsPerTile;

            var color = flag.State switch
            {
                UwFlagState.Down => UwColors.Neutral,
                UwFlagState.Raising => Color.InterpolateBetween(UwColors.Neutral, UwColors.Of(flag.Actor), t),
                UwFlagState.Raised => UwColors.Of(flag.OwnerTeam),
                _ => Color.InterpolateBetween(UwColors.Of(flag.OwnerTeam), UwColors.Neutral, t),
            };

            _sprite.LayerSetScale((uid, sprite), UwFlagLayers.Cloth, new Vector2(scaleX, scaleY));
            _sprite.LayerSetOffset((uid, sprite), UwFlagLayers.Cloth, new Vector2(0f, offsetY));
            _sprite.LayerSetColor((uid, sprite), UwFlagLayers.Cloth, color);
        }
    }

    private static float Progress(UwFlagComponent flag, TimeSpan now)
    {
        var total = (flag.StateEnd - flag.StateStart).TotalSeconds;
        if (total <= 0)
            return 1f;

        return (float) Math.Clamp((now - flag.StateStart).TotalSeconds / total, 0.0, 1.0);
    }
}

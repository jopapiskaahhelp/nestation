// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.Zombies;
using Robust.Client.GameObjects;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._Nestation.Zombies;

/// <summary>
/// Grows the mutant's sprite and lays muscles and cocoons over the zombie's own look.
/// </summary>
public sealed partial class ZombieEvolutionSystem : SharedZombieEvolutionSystem
{
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly ResPath Rsi = new("/Textures/_nestation/Mobs/Zombies/mutant.rsi");

    private const string MusclesKey = "zombieMutantMuscles";
    private const string CocoonsKey = "zombieMutantCocoons";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ZombieMutantComponent, ComponentShutdown>(OnShutdown);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var query = EntityQueryEnumerator<ZombieMutantComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var comp, out var sprite))
        {
            comp.OriginalScale ??= sprite.Scale;
            comp.OriginalOffset ??= sprite.Offset;

            var progress = 1f;
            var duration = (float) (comp.MutationEnd - comp.MutationStart).TotalSeconds;
            if (comp.Mutating && duration > 0f)
                progress = Math.Clamp((float) (_timing.CurTime - comp.MutationStart).TotalSeconds / duration, 0f, 1f);

            Entity<SpriteComponent?> ent = (uid, sprite);

            // Stop and convulse, then muscles swell together with the body, cocoons burst out last.
            var growth = Smooth((progress - 0.2f) / 0.8f);
            _sprite.SetScale(ent, comp.OriginalScale.Value * float.Lerp(1f, comp.SpriteScale, growth));

            var offset = comp.OriginalOffset.Value;
            if (comp.Mutating && progress < 1f)
            {
                var time = (float) _timing.RealTime.TotalSeconds;
                offset += new Vector2(MathF.Sin(time * 47f) * 0.05f, MathF.Cos(time * 31f) * 0.025f);
            }

            _sprite.SetOffset(ent, offset);

            SetOverlay(ent, MusclesKey, "muscles", Smooth((progress - 0.15f) / 0.55f));
            SetOverlay(ent, CocoonsKey, "cocoons", Smooth((progress - 0.55f) / 0.35f));
        }
    }

    private static float Smooth(float value)
    {
        value = Math.Clamp(value, 0f, 1f);
        return value * value * (3f - 2f * value);
    }

    private void SetOverlay(Entity<SpriteComponent?> ent, string key, string state, float alpha)
    {
        if (!_sprite.LayerMapTryGet(ent, key, out var layer, false))
        {
            layer = _sprite.AddLayer(ent, new SpriteSpecifier.Rsi(Rsi, state));
            _sprite.LayerMapSet(ent, key, layer);
        }

        _sprite.LayerSetVisible(ent, layer, alpha > 0f);
        _sprite.LayerSetColor(ent, layer, Color.White.WithAlpha(alpha));
    }

    private void OnShutdown(Entity<ZombieMutantComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent) || !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        Entity<SpriteComponent?> target = (ent.Owner, sprite);
        _sprite.RemoveLayer(target, MusclesKey, false);
        _sprite.RemoveLayer(target, CocoonsKey, false);

        if (ent.Comp.OriginalScale is { } scale)
            _sprite.SetScale(target, scale);

        if (ent.Comp.OriginalOffset is { } offset)
            _sprite.SetOffset(target, offset);
    }
}

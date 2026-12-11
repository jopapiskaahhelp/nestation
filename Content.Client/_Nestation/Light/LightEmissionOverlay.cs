// Nestation New City CC BY-NC 3.0
// Based on Starlight (https://github.com/ss14Starlight/space-station-14), Modified MIT License
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Client.Graphics;
using Content.Client.Light.EntitySystems;
using Content.Shared._Nestation.CCVars;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.Light;

/// <summary>
/// Captures what glows on its own (screens, lamps, airlock lights) for <see cref="GlobalIlluminationOverlay"/>.
/// </summary>
public sealed partial class LightEmissionOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> _emissionShader = "GiEmissionExtract";
    private static readonly ProtoId<ShaderPrototype> _maskShader = "GiClear";
    private static readonly ProtoId<ShaderPrototype> _copyShader = "LightTonemapCopy";

    private const float EmissionScale = 0.25f;
    private const float MovingSpriteMargin = 0.25f;

    private static readonly TextureSampleParameters _smoothSampling = new() { Filter = true };

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEntityManager _entMan = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private ILightManager _lightManager = default!;
    [Dependency] private ILogManager _log = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    public const int ContentZIndex = -130;

    private readonly OverlayResourceCache<CachedResources> _resources = new();
    private readonly GridStencilSystem _gridStencil;
    private readonly EntityLookupSystem _lookup;
    private readonly SpriteSystem _sprite;
    private readonly SharedTransformSystem _xform;
    private readonly ShaderInstance _emissionShaderInst;
    private readonly ShaderInstance _maskShaderInst;
    private readonly ShaderInstance _copyShaderInst;
    private readonly CVarSubscriptions _cvars;

    private readonly HashSet<Entity<SpriteComponent>> _movingSprites = [];
    private readonly List<Box2> _movingSpriteBounds = [];

    private bool _giOn;
    private bool _emissionOn;
    private float _threshold;
    private float _strength;
    private float _bloomBlur;
    private bool _bloomOn;

    public LightEmissionOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = ContentZIndex;

        _gridStencil = _entMan.System<GridStencilSystem>();
        _lookup = _entMan.System<EntityLookupSystem>();
        _sprite = _entMan.System<SpriteSystem>();
        _xform = _entMan.System<SharedTransformSystem>();
        _emissionShaderInst = _proto.Index(_emissionShader).InstanceUnique();
        _maskShaderInst = _proto.Index(_maskShader).InstanceUnique();
        _copyShaderInst = _proto.Index(_copyShader).InstanceUnique();

        _cvars = new CVarSubscriptions(_cfg);
        _cvars.Track(NestationLightCVars.GlobalIllumination, v => _giOn = v);
        _cvars.Track(NestationLightCVars.GlobalIlluminationEmission, v => _emissionOn = v);
        _cvars.Track(NestationLightCVars.GlobalIlluminationEmissionThreshold, v => _threshold = Math.Clamp(v, 0f, 1f));
        _cvars.Track(NestationLightCVars.MiamiGlow, v => _bloomOn = v > 0f);
        _cvars.Track(NestationLightCVars.MiamiGlowSize, v => _bloomBlur = 14f * Math.Clamp(v, 0f, 4f));
        _cvars.Track(NestationLightCVars.GlobalIlluminationEmissionStrength, v => _strength = MathF.Max(0f, v));
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        var eye = args.Viewport.Eye;
        if (!_giOn || !_emissionOn || eye == null || eye != _eye.CurrentEye)
            return false;

        return eye.DrawLight
            && _lightManager.Enabled
            && _lightManager.DrawLighting
            && _entMan.TryGetComponent<MapComponent>(args.MapUid, out var map)
            && map.LightingEnabled;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        var viewport = args.Viewport;
        var size = new Vector2i(
            Math.Max(1, (int) MathF.Ceiling(viewport.Size.X * EmissionScale)),
            Math.Max(1, (int) MathF.Ceiling(viewport.Size.Y * EmissionScale)));

        var res = _resources.GetForViewport(viewport, static _ => new CachedResources());
        if (res.Emission?.Size != size)
        {
            if (res.FailedSize == size)
                return;

            res.Emission?.Dispose();
            res.Emission = null;
            res.Bloom?.Dispose();
            res.Bloom = null;
            res.BloomBuffer?.Dispose();
            res.BloomBuffer = null;
            try
            {
                res.Emission = _clyde.CreateRenderTarget(size,
                    new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba16F),
                    _smoothSampling,
                    name: "gi-emission");

                var bloomSize = new Vector2i(Math.Max(1, size.X / 2), Math.Max(1, size.Y / 2));
                res.Bloom = _clyde.CreateRenderTarget(bloomSize,
                    new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba16F),
                    _smoothSampling,
                    name: "gi-bloom");
                res.BloomBuffer = _clyde.CreateRenderTarget(bloomSize,
                    new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba16F),
                    _smoothSampling,
                    name: "gi-bloom-buffer");
            }
            catch (Exception e)
            {
                res.FailedSize = size;
                _log.GetSawmill("light").Warning($"Glow capture disabled, can't create a float render target: {e.Message}");
                return;
            }
        }

        var target = res.Emission;
        var handle = args.WorldHandle;
        var matrix = target.GetWorldToLocalMatrix(viewport.Eye!, viewport.RenderScale * (size / (Vector2) viewport.Size));
        var bounds = args.WorldBounds.Enlarged(1f);
        var stencil = _gridStencil.GetNonSpaceStencil(args);

        _emissionShaderInst.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _emissionShaderInst.SetParameter("LIGHT_TEXTURE", viewport.LightRenderTarget.Texture);
        _emissionShaderInst.SetParameter("STENCIL_TEXTURE", stencil.Texture);
        _emissionShaderInst.SetParameter("targetSize", (Vector2) size);
        _emissionShaderInst.SetParameter("threshold", _threshold);
        _emissionShaderInst.SetParameter("emissionStrength", _strength);
        _emissionShaderInst.SetParameter("starlight", Vector3.Zero);
        _maskShaderInst.SetParameter("STENCIL_TEXTURE", stencil.Texture);
        _maskShaderInst.SetParameter("targetSize", (Vector2) size);

        // Only anchored things feed the bounce light, anything that moves would leave a trail behind.
        _movingSprites.Clear();
        _movingSpriteBounds.Clear();
        _lookup.GetEntitiesIntersecting(args.MapId, args.WorldAABB, _movingSprites,
            LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Approximate);
        var eyeRotation = viewport.Eye!.Rotation;
        foreach (var sprite in _movingSprites)
        {
            if (!sprite.Comp.Visible || _entMan.GetComponent<TransformComponent>(sprite.Owner).Anchored)
                continue;

            var (position, rotation) = _xform.GetWorldPositionRotation(sprite.Owner);
            var spriteBounds = _sprite.CalculateBounds(sprite, position, rotation, eyeRotation);
            _movingSpriteBounds.Add(spriteBounds.CalcBoundingBox().Enlarged(MovingSpriteMargin));
        }

        _movingSprites.Clear();

        handle.RenderInRenderTarget(target,
            () =>
            {
                handle.UseShader(_emissionShaderInst);
                handle.SetTransform(matrix);
                handle.DrawRect(bounds, Color.White);

                handle.UseShader(_maskShaderInst);
                foreach (var box in _movingSpriteBounds)
                {
                    handle.DrawRect(box, Color.Transparent);
                }
            }, Color.Black);

        _movingSpriteBounds.Clear();

        var bloom = res.Bloom!;
        if (_bloomOn)
        {
            var bloomMatrix = bloom.GetWorldToLocalMatrix(viewport.Eye!, viewport.RenderScale * (bloom.Size / (Vector2) viewport.Size));
            _copyShaderInst.SetParameter("targetSize", (Vector2) bloom.Size);
            handle.RenderInRenderTarget(bloom,
                () =>
                {
                    handle.UseShader(_copyShaderInst);
                    handle.SetTransform(bloomMatrix);
                    handle.DrawTextureRect(target.Texture, bounds);
                }, Color.Black);
        }

        handle.UseShader(null);
        handle.SetTransform(Matrix3x2.Identity);

        if (_bloomOn && _bloomBlur > 0f)
            _clyde.BlurRenderTarget(viewport, bloom, res.BloomBuffer!, viewport.Eye!, _bloomBlur);

        res.Frame = _timing.CurFrame;
        res.Bounds = args.WorldBounds;
        res.Map = args.MapId;
    }

    /// <summary>
    /// The glowing sprites of the previous frame, with the world area they cover.
    /// </summary>
    public bool TryGetEmission(IClydeViewport viewport,
        MapId map,
        [NotNullWhen(true)] out Texture? texture,
        out Box2Rotated bounds)
    {
        texture = null;
        bounds = default;
        var res = _resources.GetForViewport(viewport, static _ => new CachedResources());
        if (res.Emission == null
            || res.Frame + 1 < _timing.CurFrame
            || res.Map != map)
        {
            return false;
        }

        texture = res.Emission.Texture;
        bounds = res.Bounds;
        return true;
    }

    /// <summary>
    /// The glowing sprites blurred into a soft halo, aligned with the screen.
    /// </summary>
    public bool TryGetBloom(IClydeViewport viewport, MapId map, [NotNullWhen(true)] out Texture? texture)
    {
        texture = null;
        var res = _resources.GetForViewport(viewport, static _ => new CachedResources());
        if (res.Bloom == null
            || res.Frame + 1 < _timing.CurFrame
            || res.Map != map)
        {
            return false;
        }

        texture = res.Bloom.Texture;
        return true;
    }

    protected override void DisposeBehavior()
    {
        _cvars.Dispose();
        _resources.Dispose();

        base.DisposeBehavior();
    }

    private sealed class CachedResources : IDisposable
    {
        public IRenderTexture? Emission;
        public IRenderTexture? Bloom;
        public IRenderTexture? BloomBuffer;
        public Vector2i? FailedSize;
        public uint Frame;
        public Box2Rotated Bounds;
        public MapId Map;

        public void Dispose()
        {
            Emission?.Dispose();
            Emission = null;
            Bloom?.Dispose();
            Bloom = null;
            BloomBuffer?.Dispose();
            BloomBuffer = null;
        }
    }
}

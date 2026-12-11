// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.CCVars;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._Nestation.Light;

public sealed partial class MiamiGradeOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> _shader = "MiamiGrade";

    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private ILogManager _log = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    public const int ContentZIndex = 50;

    private readonly ShaderInstance _shaderInst;
    private readonly CVarSubscriptions _cvars;
    private bool _loggedSkip;
    private bool _loggedDraw;

    public MiamiGradeOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = ContentZIndex;
        _shaderInst = _proto.Index(_shader).InstanceUnique();

        _cvars = new CVarSubscriptions(_cfg);
        _cvars.Track(NestationLightCVars.MiamiStrength, v => _shaderInst.SetParameter("strength", Math.Clamp(v, 0f, 1f)));
        _cvars.Track(NestationLightCVars.MiamiSaturation, v => _shaderInst.SetParameter("saturation", MathF.Max(0f, v)));
        _cvars.Track(NestationLightCVars.MiamiContrast, v => _shaderInst.SetParameter("contrast", MathF.Max(0f, v)));
        _cvars.Track(NestationLightCVars.MiamiTint, v => _shaderInst.SetParameter("tint", MathF.Max(0f, v)));
        _cvars.Track(NestationLightCVars.MiamiGlow, v => _shaderInst.SetParameter("glow", MathF.Max(0f, v)));
        _cvars.Track(NestationLightCVars.MiamiVignette, v => _shaderInst.SetParameter("vignette", Math.Clamp(v, 0f, 1f)));
        _cvars.Track(NestationLightCVars.MiamiGlowSize, v => _shaderInst.SetParameter("glowSize", Math.Clamp(v, 0.1f, 4f)));
        _cvars.Track(NestationLightCVars.MiamiGlowThreshold, v => _shaderInst.SetParameter("glowThreshold", Math.Clamp(v, 0f, 1f)));
        _cvars.Track(NestationLightCVars.MiamiHaze, v => _shaderInst.SetParameter("haze", MathF.Max(0f, v)));
        _cvars.Track(NestationLightCVars.MiamiWarmth, v => _shaderInst.SetParameter("warmth", Math.Clamp(v, 0f, 1f)));
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        var draw = args.Viewport.Eye == _eye.CurrentEye;
        if (!draw && !_loggedSkip)
        {
            _loggedSkip = true;
            _log.GetSawmill("miami").Info("skipping a viewport, its eye is not the current eye");
        }

        return draw;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        if (!_loggedDraw)
        {
            _loggedDraw = true;
            _log.GetSawmill("miami").Info($"first frame drawn, viewport {args.Viewport.Size}, bounds {args.WorldBounds}");
        }

        var handle = args.WorldHandle;
        _shaderInst.SetParameter("SCREEN_TEXTURE", ScreenTexture);

        var emission = Texture.Black;
        if (_overlays.TryGetOverlay<LightEmissionOverlay>(out var source)
            && source.TryGetEmission(args.Viewport, args.MapId, out var emissionTexture, out _))
        {
            emission = emissionTexture;
        }

        _shaderInst.SetParameter("EMISSION_TEXTURE", emission);
        handle.UseShader(_shaderInst);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }

    protected override void DisposeBehavior()
    {
        _cvars.Dispose();
        base.DisposeBehavior();
    }
}

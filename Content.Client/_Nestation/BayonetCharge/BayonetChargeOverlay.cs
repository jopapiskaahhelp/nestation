using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.BayonetCharge;

public sealed partial class BayonetChargeOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> HazeShader = "Cataracts";

    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IConfigurationManager _configManager = default!;

    public override bool RequestScreenTexture => true;
    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    private readonly ShaderInstance _shader;

    private const float MaxStrength = 0.28f;
    private const float FadeIn = 0.3f;
    private const float FadeOut = 0.8f;

    private float _strength;

    public bool Active;

    public BayonetChargeOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _prototypeManager.Index(HazeShader).InstanceUnique();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        if (Active)
            _strength = Math.Min(MaxStrength, _strength + args.DeltaSeconds * MaxStrength / FadeIn);
        else
            _strength = Math.Max(0f, _strength - args.DeltaSeconds * MaxStrength / FadeOut);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (_strength <= 0.001f)
            return false;

        if (!_entityManager.TryGetComponent(_playerManager.LocalSession?.AttachedEntity, out EyeComponent? eyeComp))
            return false;

        return args.Viewport.Eye == eyeComp.Eye;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        var zoom = 1f;
        if (_entityManager.TryGetComponent(_playerManager.LocalSession?.AttachedEntity, out EyeComponent? eyeComp))
            zoom = eyeComp.Zoom.X;

        var distortion = _configManager.GetCVar(CCVars.DisableBlurryVision) ? 0f : _strength * _strength;

        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("LIGHT_TEXTURE", args.Viewport.LightRenderTarget.Texture);
        _shader.SetParameter("Zoom", zoom);
        _shader.SetParameter("DistortionScalar", distortion);
        _shader.SetParameter("CloudinessScalar", _strength);

        args.WorldHandle.UseShader(_shader);
        args.WorldHandle.DrawRect(args.WorldBounds, Color.White);
        args.WorldHandle.UseShader(null);
    }
}

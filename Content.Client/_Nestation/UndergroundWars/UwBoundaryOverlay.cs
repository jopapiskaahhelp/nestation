// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwBoundaryOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> Shader = "UwBoundaryGrey";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(0.6);

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ILocalizationManager _loc = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IResourceCache _cache = default!;

    private readonly ShaderInstance _shader;
    private readonly Font _title;
    private readonly Font _time;

    private TimeSpan _received = TimeSpan.MinValue;
    private float _left;
    private float _strength;

    public override OverlaySpace Space => OverlaySpace.WorldSpace | OverlaySpace.ScreenSpace;
    public override bool RequestScreenTexture => true;

    public UwBoundaryOverlay()
    {
        IoCManager.InjectDependencies(this);

        _shader = _prototypes.Index(Shader).InstanceUnique();
        var font = _cache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf");
        _title = new VectorFont(font, 30);
        _time = new VectorFont(font, 56);
        ZIndex = 20;
    }

    public void SetTime(float left)
    {
        _left = left;
        _received = _timing.RealTime;
    }

    private bool Active => _received != TimeSpan.MinValue && _timing.RealTime - _received < Timeout;

    protected override void FrameUpdate(Robust.Shared.Timing.FrameEventArgs args)
    {
        _strength = Math.Clamp(_strength + args.DeltaSeconds * (Active ? 1.2f : -2.5f), 0f, 1f);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _strength > 0f;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.Space == OverlaySpace.WorldSpace)
        {
            if (ScreenTexture == null)
                return;

            _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
            _shader.SetParameter("strength", _strength);
            args.WorldHandle.UseShader(_shader);
            args.WorldHandle.DrawRect(args.WorldBounds, Color.White);
            args.WorldHandle.UseShader(null);
            return;
        }

        if (!Active)
            return;

        var handle = args.ScreenHandle;
        var bounds = args.ViewportBounds;
        var cx = bounds.Left + bounds.Width / 2f;
        var y = bounds.Top + bounds.Height * 0.62f;

        Centered(handle, _title, _loc.GetString("uw-boundary-warning").ToUpperInvariant(), cx, y, Color.White);

        var left = MathF.Max(0f, _left - (float) (_timing.RealTime - _received).TotalSeconds);
        Centered(handle, _time, $"00:{(int) MathF.Ceiling(left):00}", cx, y + 56f, Color.FromHex("#ff5548"));
    }

    private static void Centered(DrawingHandleScreen handle, Font font, string text, float cx, float y, Color color)
    {
        var size = handle.GetDimensions(font, text, 1f);
        var pos = new Vector2(cx - size.X / 2f, y);
        handle.DrawString(font, pos + new Vector2(2f, 2f), text, Color.Black.WithAlpha(0.8f));
        handle.DrawString(font, pos, text, color);
    }
}

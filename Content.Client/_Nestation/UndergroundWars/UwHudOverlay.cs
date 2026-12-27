// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwHudOverlay : Overlay
{
    private const float PanelHalf = 300f;
    private const float PanelHeight = 78f;
    private const float BarWidth = 220f;
    private const float BarHeight = 16f;
    private const float FlagSpacing = 46f;
    private const float FlagRadius = 16f;
    private const float TimerHalf = 120f;
    private const float CollapseTime = 0.5f;
    private const float FlashTime = 0.15f;
    private const float ExpandTime = 0.45f;

    private static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(3.5);
    private static readonly TimeSpan BannerTime = TimeSpan.FromSeconds(10);
    private static readonly Color Shadow = Color.Black.WithAlpha(0.8f);
    private static readonly Color PanelColor = Color.FromHex("#0b0c0f").WithAlpha(0.72f);
    private static readonly Color PanelBorder = Color.FromHex("#3a3d45");
    private static readonly Color BarBack = Color.FromHex("#15161a");
    private static readonly Color Tick = Color.Black.WithAlpha(0.45f);

    [Dependency] private IResourceCache _cache = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ILocalizationManager _loc = default!;

    private readonly Font _num;
    private readonly Font _name;
    private readonly Font _letter;
    private readonly Font _big;
    private readonly Font _small;

    private UwHudStateEvent? _state;
    private TimeSpan _received;
    private TimeSpan _bannerStart;
    private UwPhase _lastPhase = UwPhase.Capture;
    private UwTeam _lastTeam;
    private float _front = -1f;
    private TimeSpan _morphStart;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public bool IsActive => _state != null && _timing.RealTime - _received <= StateTimeout;

    public UwHudOverlay()
    {
        IoCManager.InjectDependencies(this);

        var font = _cache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf");
        _num = new VectorFont(font, 24);
        _name = new VectorFont(font, 12);
        _letter = new VectorFont(font, 15);
        _big = new VectorFont(font, 30);
        _small = new VectorFont(font, 16);
    }

    public bool SetState(UwHudStateEvent state)
    {
        var now = _timing.RealTime;
        var fresh = _state != null && now - _received <= StateTimeout;
        var started = fresh && _lastPhase == UwPhase.Capture && state.Phase == UwPhase.Assault;

        if (started)
            _morphStart = now;
        else if (!fresh)
            _morphStart = now - TimeSpan.FromSeconds(CollapseTime + FlashTime + ExpandTime);

        if (state.Phase != _lastPhase || state.Team != _lastTeam || now - _received > StateTimeout)
            _bannerStart = now;

        _lastPhase = state.Phase;
        _lastTeam = state.Team;
        _state = state;
        _received = now;
        return started;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var state = _state;
        if (state == null || _timing.RealTime - _received > StateTimeout)
            return;

        var handle = args.ScreenHandle;
        var width = args.ViewportBounds.Width;
        var height = args.ViewportBounds.Height;
        var cx = width / 2f;
        const float top = 12f;

        if (state.Phase == UwPhase.Transition)
            return;

        if (state.Stage != UwStage.None)
        {
            if (state.Phase == UwPhase.Siege)
                DrawSiege(handle, state, cx, top, width, height);

            return;
        }

        _front = -1f;

        if (state.Phase == UwPhase.Capture)
            DrawPanel(handle, state, cx, top);
        else
            DrawMorph(handle, state, cx, top);

        if (state.Phase != UwPhase.Assault || state.Team == UwTeam.None)
            return;

        var banner = _loc.GetString(state.Team == state.Attacker ? "uw-hud-attack" : "uw-hud-defend");
        var color = UwColors.Of(state.Team);

        if (_timing.RealTime - _bannerStart < BannerTime)
            DrawCentered(handle, _big, banner, width, height * 0.3f, color);
        else
            DrawCentered(handle, _small, banner, width, top + PanelHeight + 6f, color);
    }

    private void DrawSiege(DrawingHandleScreen handle, UwHudStateEvent state, float cx, float top, float width, float height)
    {
        DrawTimer(handle, state, cx, top);

        const float half = 260f;
        var barY = top + PanelHeight + 30f;
        var left = cx - half;
        var right = cx + half;
        var first = left + half * 2f / 3f;
        var second = left + half * 4f / 3f;

        var captured = state.Step - 1;
        var target = captured == 0 ? second : (first + second) / 2f;
        _front = _front < 0f ? target : MathHelper.Lerp(_front, target, 0.05f);

        var deep = UwColors.Of(UwTeam.Deep);
        var surface = UwColors.Of(UwTeam.Surface);
        handle.DrawRect(new UIBox2(left - 4f, barY - 4f, right + 4f, barY + BarHeight + 4f), PanelColor);
        handle.DrawRect(new UIBox2(left, barY, _front, barY + BarHeight), deep);
        handle.DrawRect(new UIBox2(_front, barY, right, barY + BarHeight), surface);
        handle.DrawRect(new UIBox2(_front - 2f, barY - 3f, _front + 2f, barY + BarHeight + 3f), Color.White);
        handle.DrawRect(new UIBox2(left, barY, right, barY + BarHeight), PanelBorder, false);

        var middle = barY + BarHeight / 2f;
        if (state.Stage == UwStage.Surface)
        {
            if (state.Flags.Count >= 2)
            {
                DrawFlag(handle, state.Flags[1], new Vector2(first, middle));
                DrawFlag(handle, state.Flags[0], new Vector2(second, middle));
            }
        }
        else
        {
            var king = new UwHudFlag(_loc.GetString("uw-hud-king-letter"), UwTeam.Deep, UwTeam.None, UwFlagState.Raised, 1f);
            DrawFlag(handle, king, new Vector2(first, middle));
            if (state.Flags.Count >= 1)
                DrawFlag(handle, state.Flags[0], new Vector2(second, middle));
        }

        var nameY = barY + BarHeight + 6f;
        var goal = _loc.GetString(state.Stage == UwStage.Surface ? "uw-hud-gate" : "uw-hud-throne").ToUpperInvariant();
        var start = _loc.GetString("uw-team-surface").ToUpperInvariant();
        var startDim = handle.GetDimensions(_name, start, 1f);
        handle.DrawString(_name, new Vector2(left, nameY), goal, deep);
        handle.DrawString(_name, new Vector2(right - startDim.X, nameY), start, surface);

        if (state.Team == UwTeam.None)
            return;

        var attack = state.Team == UwTeam.Surface;
        var king2 = attack && state.KingExposed;
        var key = king2 ? "uw-hud-kill-king" : attack ? "uw-hud-siege-attack" : "uw-hud-siege-defend";
        var color = king2 ? Color.FromHex("#ff5040") : UwColors.Of(state.Team);
        var font = _timing.RealTime - _bannerStart < BannerTime ? _big : _small;
        DrawCentered(handle, font, _loc.GetString(key), width, nameY + 24f, color);
    }

    private void DrawMorph(DrawingHandleScreen handle, UwHudStateEvent state, float cx, float top)
    {
        var t = (float) (_timing.RealTime - _morphStart).TotalSeconds;

        if (t < CollapseTime)
        {
            var k = Math.Clamp(t / CollapseTime, 0f, 1f);
            var scale = 1f - k * k * k;
            handle.SetTransform(Matrix3x2.CreateScale(new Vector2(scale, 1f), new Vector2(cx, top)));
            DrawPanel(handle, state, cx, top);
            handle.SetTransform(Matrix3x2.Identity);

            var half = PanelHalf * scale;
            var edge = Color.White.WithAlpha(0.4f + 0.6f * k);
            handle.DrawRect(new UIBox2(cx - half - 3f, top, cx - half, top + PanelHeight), edge);
            handle.DrawRect(new UIBox2(cx + half, top, cx + half + 3f, top + PanelHeight), edge);
            return;
        }

        if (t < CollapseTime + FlashTime)
        {
            var k = (t - CollapseTime) / FlashTime;
            var mid = top + PanelHeight / 2f;
            var half = PanelHeight / 2f * (1f + 0.5f * MathF.Sin(k * MathF.PI));
            handle.DrawRect(new UIBox2(cx - 9f, mid - half, cx + 9f, mid + half), Color.White.WithAlpha(0.25f));
            handle.DrawRect(new UIBox2(cx - 3f, mid - half, cx + 3f, mid + half), Color.White);
            return;
        }

        var grow = Math.Clamp((t - CollapseTime - FlashTime) / ExpandTime, 0f, 1f) - 1f;
        var size = 1f + 2.7f * grow * grow * grow + 1.7f * grow * grow;
        handle.SetTransform(Matrix3x2.CreateScale(new Vector2(size, 1f), new Vector2(cx, top)));
        DrawTimer(handle, state, cx, top);
        handle.SetTransform(Matrix3x2.Identity);
    }

    private void DrawTimer(DrawingHandleScreen handle, UwHudStateEvent state, float cx, float top)
    {
        var left = state.TimeLeft;
        if (state.Phase is UwPhase.Assault or UwPhase.Siege)
            left -= (float) (_timing.RealTime - _received).TotalSeconds;

        var seconds = (int) MathF.Ceiling(MathF.Max(0f, left));
        var urgent = state.Phase is UwPhase.Assault or UwPhase.Siege && seconds <= 30;
        var pulse = urgent ? 0.5f + 0.5f * MathF.Sin((float) _timing.RealTime.TotalSeconds * 8f) : 0f;
        var defender = UwColors.Of(UwJobs.Opposite(state.Attacker));
        var border = urgent ? Color.InterpolateBetween(defender, Color.Red, pulse) : defender;

        var panel = new UIBox2(cx - TimerHalf, top, cx + TimerHalf, top + PanelHeight);
        handle.DrawRect(panel, PanelColor);
        handle.DrawRect(panel, border, false);
        handle.DrawRect(new UIBox2(panel.Left, panel.Bottom - 4f, panel.Right, panel.Bottom), border);

        var title = _loc.GetString(state.Phase == UwPhase.Siege ? "uw-hud-siege-timer" : "uw-hud-timer").ToUpperInvariant();
        var titleDim = handle.GetDimensions(_name, title, 1f);
        handle.DrawString(_name, new Vector2(cx - titleDim.X / 2f, top + 6f), title, Color.White.WithAlpha(0.85f));

        var time = $"{seconds / 60:00}:{seconds % 60:00}";
        var timeDim = handle.GetDimensions(_big, time, 1f);
        var pos = new Vector2(cx - timeDim.X / 2f, top + 26f);
        handle.DrawString(_big, pos + new Vector2(2f, 2f), time, Shadow);
        handle.DrawString(_big, pos, time, urgent ? Color.InterpolateBetween(Color.White, Color.Red, pulse) : Color.White);
    }

    private void DrawPanel(DrawingHandleScreen handle, UwHudStateEvent state, float cx, float top)
    {
        var panel = new UIBox2(cx - PanelHalf, top, cx + PanelHalf, top + PanelHeight);
        handle.DrawRect(panel, PanelColor);
        handle.DrawRect(panel, PanelBorder, false);

        var barY = top + 34f;
        var deepRate = 0;
        var surfaceRate = 0;
        foreach (var flag in state.Flags)
        {
            if (flag.State != UwFlagState.Raised)
                continue;

            if (flag.Owner == UwTeam.Deep)
                deepRate++;
            else if (flag.Owner == UwTeam.Surface)
                surfaceRate++;
        }

        var live = state.Phase == UwPhase.Capture;
        DrawBar(handle, state, UwTeam.Deep, state.DeepScore, live ? deepRate : 0, cx, top, barY, true);
        DrawBar(handle, state, UwTeam.Surface, state.SurfaceScore, live ? surfaceRate : 0, cx, top, barY, false);

        var count = state.Flags.Count;
        for (var i = 0; i < count; i++)
        {
            var x = cx + (i - (count - 1) / 2f) * FlagSpacing;
            DrawFlag(handle, state.Flags[i], new Vector2(x, barY + BarHeight / 2f));
        }
    }

    private void DrawBar(DrawingHandleScreen handle, UwHudStateEvent state, UwTeam team, int score, int rate, float cx, float top, float barY, bool left)
    {
        var color = UwColors.Of(team);
        var bright = Color.InterpolateBetween(color, Color.White, 0.35f);
        var dark = Color.InterpolateBetween(color, Color.Black, 0.35f);
        var progress = Math.Clamp(score / (float) Math.Max(1, state.WinScore), 0f, 1f);

        var outer = left ? cx - PanelHalf + 30f : cx + PanelHalf - 30f;
        var inner = left ? outer + BarWidth : outer - BarWidth;
        var x0 = Math.Min(outer, inner);
        var x1 = Math.Max(outer, inner);

        handle.DrawRect(new UIBox2(x0, barY, x1, barY + BarHeight), BarBack);

        var fill = BarWidth * progress;
        if (fill > 0.5f)
        {
            var fx0 = left ? x0 : x1 - fill;
            var fx1 = left ? x0 + fill : x1;
            var mid = barY + BarHeight * 0.5f;
            handle.DrawRect(new UIBox2(fx0, barY, fx1, mid), bright);
            handle.DrawRect(new UIBox2(fx0, mid, fx1, barY + BarHeight), dark);
            var capX = left ? fx1 - 2f : fx0;
            handle.DrawRect(new UIBox2(capX, barY, capX + 2f, barY + BarHeight), Color.White.WithAlpha(0.85f));
        }

        for (var i = 1; i < 9; i++)
        {
            var tx = x0 + BarWidth * i / 9f;
            handle.DrawLine(new Vector2(tx, barY), new Vector2(tx, barY + BarHeight), Tick);
        }

        handle.DrawRect(new UIBox2(x0, barY, x1, barY + BarHeight), PanelBorder, false);

        var number = score.ToString();
        var numDim = handle.GetDimensions(_num, number, 1f);
        var numX = left ? outer : outer - numDim.X;
        handle.DrawString(_num, new Vector2(numX + 1f, top + 3f), number, Shadow);
        handle.DrawString(_num, new Vector2(numX, top + 2f), number, Color.White);

        if (rate > 0)
        {
            var rateText = $"+{rate}";
            var rateDim = handle.GetDimensions(_name, rateText, 1f);
            var rateX = left ? inner - rateDim.X : inner;
            handle.DrawString(_name, new Vector2(rateX, top + 12f), rateText, color);
        }

        var name = _loc.GetString(team == UwTeam.Deep ? "uw-team-deep" : "uw-team-surface").ToUpperInvariant();
        var nameDim = handle.GetDimensions(_name, name, 1f);
        var nameX = left ? outer : outer - nameDim.X;
        var nameY = barY + BarHeight + 4f;
        handle.DrawString(_name, new Vector2(nameX, nameY), name, color);

        if (state.Team == team)
        {
            handle.DrawRect(new UIBox2(nameX, nameY + nameDim.Y + 1f, nameX + nameDim.X, nameY + nameDim.Y + 3f), Color.White.WithAlpha(0.9f));
        }
    }

    private void DrawFlag(DrawingHandleScreen handle, UwHudFlag flag, Vector2 pos)
    {
        var ownerColor = UwColors.Of(flag.Owner);
        handle.DrawCircle(pos, FlagRadius + 2f, Color.Black.WithAlpha(0.85f));
        handle.DrawCircle(pos, FlagRadius, ownerColor);
        handle.DrawCircle(pos, FlagRadius - 3f, BarBack);

        if (flag.Owner != UwTeam.None && flag.State == UwFlagState.Raised)
            handle.DrawCircle(pos, FlagRadius - 5f, ownerColor.WithAlpha(0.35f));

        if (flag.State is UwFlagState.Raising or UwFlagState.Lowering)
        {
            var arcColor = UwColors.Of(flag.Actor);
            for (var r = FlagRadius + 3f; r <= FlagRadius + 5f; r += 1f)
                DrawArc(handle, pos, r, flag.Progress, arcColor);
        }

        var dim = handle.GetDimensions(_letter, flag.Point, 1f);
        var textPos = pos - dim / 2f;
        handle.DrawString(_letter, textPos + new Vector2(1f, 1f), flag.Point, Shadow);
        handle.DrawString(_letter, textPos, flag.Point, Color.White);
    }

    private static void DrawArc(DrawingHandleScreen handle, Vector2 center, float radius, float progress, Color color)
    {
        var steps = Math.Max(1, (int) (Math.Clamp(progress, 0f, 1f) * 40f));
        var prev = center + new Vector2(0f, -radius);

        for (var i = 1; i <= steps; i++)
        {
            var angle = -MathF.PI / 2f + MathF.PI * 2f * Math.Clamp(progress, 0f, 1f) * i / steps;
            var next = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            handle.DrawLine(prev, next, color);
            prev = next;
        }
    }

    private static void DrawCentered(DrawingHandleScreen handle, Font font, string text, float width, float y, Color color)
    {
        var dim = handle.GetDimensions(font, text, 1f);
        var x = (width - dim.X) / 2f;
        handle.DrawString(font, new Vector2(x + 2f, y + 2f), text, Shadow);
        handle.DrawString(font, new Vector2(x, y), text, color);
    }
}

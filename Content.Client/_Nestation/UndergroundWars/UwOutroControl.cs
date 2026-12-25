// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.UndergroundWars;

public sealed class UwOutroControl : Control
{
    private readonly IGameTiming _timing;
    private readonly TimeSpan _start;
    private readonly Font _big;
    private readonly Font _small;
    private readonly string _outcome;
    private readonly string _total;
    private readonly string _from;
    private readonly string _deep;
    private readonly string _surface;

    private float Age => (float) (_timing.RealTime - _start).TotalSeconds;

    public bool Done => Age >= UwOutroEvent.Duration;

    public UwOutroControl(UwOutroEvent ev)
    {
        _timing = IoCManager.Resolve<IGameTiming>();
        _start = _timing.RealTime;

        var font = IoCManager.Resolve<IResourceCache>().GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf");
        _big = new VectorFont(font, 24);
        _small = new VectorFont(font, 20);

        var side = ev.Winner == UwTeam.Deep ? "deep" : "surface";
        _outcome = Loc.GetString($"uw-outro-{side}-{(ev.Breach ? "breach" : "hold")}");
        _total = Loc.GetString("uw-outro-total", ("count", ev.DeepLosses + ev.SurfaceLosses));
        _from = Loc.GetString("uw-outro-from");
        _deep = Loc.GetString("uw-outro-deep", ("count", ev.DeepLosses));
        _surface = Loc.GetString("uw-outro-surface", ("count", ev.SurfaceLosses));
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var t = Age;
        var screen = Fade(t, 0f, 3f) * (1f - Fade(t, 20f, 2.5f));
        handle.DrawRect(new UIBox2(Vector2.Zero, PixelSize), Color.Black.WithAlpha(screen));

        var mid = PixelSize.Y / 2f;
        Text(handle, _big, _outcome, mid - 40f * UIScale, Fade(t, 3f, 1f) * (1f - Fade(t, 9f, 1f)), Color.White);

        var tail = 1f - Fade(t, 18.5f, 1.5f);
        Text(handle, _big, _total, mid - 90f * UIScale, Fade(t, 10f, 1f) * tail, Color.White);
        Text(handle, _small, _from, mid - 20f * UIScale, Fade(t, 12f, 0.8f) * tail, Color.LightGray);
        Text(handle, _small, _deep, mid + 20f * UIScale, Fade(t, 13f, 0.8f) * tail, UwColors.Of(UwTeam.Deep));
        Text(handle, _small, _surface, mid + 60f * UIScale, Fade(t, 14f, 0.8f) * tail, UwColors.Of(UwTeam.Surface));
    }

    private static float Fade(float time, float from, float length)
    {
        return Math.Clamp((time - from) / length, 0f, 1f);
    }

    private void Text(DrawingHandleScreen handle, Font font, string text, float y, float alpha, Color color)
    {
        if (alpha <= 0f)
            return;

        var limit = PixelSize.X * 0.75f;
        var lines = new List<string>();
        var line = string.Empty;

        foreach (var word in text.Split(' '))
        {
            var next = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length > 0 && handle.GetDimensions(font, next, UIScale).X > limit)
            {
                lines.Add(line);
                next = word;
            }

            line = next;
        }

        lines.Add(line);

        foreach (var part in lines)
        {
            var size = handle.GetDimensions(font, part, UIScale);
            handle.DrawString(font, new Vector2((PixelSize.X - size.X) / 2f, y), part, UIScale, color.WithAlpha(alpha));
            y += size.Y * 1.35f;
        }
    }
}

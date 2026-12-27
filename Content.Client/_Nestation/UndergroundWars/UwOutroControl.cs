// Nestation New City CC BY-NC 3.0
using System.Linq;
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
    private readonly string[] _texts;
    private readonly bool _showLosses;
    private readonly float _textsEnd;
    private readonly float _duration;
    private readonly string _total;
    private readonly string _from;
    private readonly string _deep;
    private readonly string _surface;

    private float Age => (float) (_timing.RealTime - _start).TotalSeconds;

    public bool Done => Age >= _duration;

    public UwOutroControl(UwOutroEvent ev)
    {
        _timing = IoCManager.Resolve<IGameTiming>();
        _start = _timing.RealTime;

        var font = IoCManager.Resolve<IResourceCache>().GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf");
        _big = new VectorFont(font, 24);
        _small = new VectorFont(font, 20);

        _texts = ev.Texts.Select(key => Loc.GetString(key)).ToArray();
        _showLosses = ev.ShowLosses;
        _textsEnd = ev.TextsEnd;
        _duration = ev.Duration;
        _total = Loc.GetString("uw-outro-total", ("count", ev.DeepLosses + ev.SurfaceLosses));
        _from = Loc.GetString("uw-outro-from");
        _deep = Loc.GetString("uw-outro-deep", ("count", ev.DeepLosses));
        _surface = Loc.GetString("uw-outro-surface", ("count", ev.SurfaceLosses));
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var t = Age;
        var fadeOut = _showLosses ? _textsEnd + 10f : _textsEnd;
        var screen = Fade(t, 0f, 3f) * (1f - Fade(t, fadeOut, 2.5f));
        handle.DrawRect(new UIBox2(Vector2.Zero, PixelSize), Color.Black.WithAlpha(screen));

        var mid = PixelSize.Y / 2f;
        for (var i = 0; i < _texts.Length; i++)
        {
            var from = UwOutroEvent.TextStart + UwOutroEvent.TextStep * i;
            var alpha = Fade(t, from, 1f) * (1f - Fade(t, from + 6f, 1f));
            Text(handle, _big, _texts[i], mid - 40f * UIScale, alpha, Color.White);
        }

        if (!_showLosses)
            return;

        var end = _textsEnd;
        var tail = 1f - Fade(t, end + 8.5f, 1.5f);
        Text(handle, _big, _total, mid - 90f * UIScale, Fade(t, end, 1f) * tail, Color.White);
        Text(handle, _small, _from, mid - 20f * UIScale, Fade(t, end + 2f, 0.8f) * tail, Color.LightGray);
        Text(handle, _small, _deep, mid + 20f * UIScale, Fade(t, end + 3f, 0.8f) * tail, UwColors.Of(UwTeam.Deep));
        Text(handle, _small, _surface, mid + 60f * UIScale, Fade(t, end + 4f, 0.8f) * tail, UwColors.Of(UwTeam.Surface));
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

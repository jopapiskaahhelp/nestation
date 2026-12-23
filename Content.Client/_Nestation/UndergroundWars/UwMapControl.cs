// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.IoC;
using Robust.Shared.Maths;

namespace Content.Client._Nestation.UndergroundWars;

public sealed partial class UwMapControl : Control
{
    private static readonly Color Background = Color.FromHex("#1d1f24");
    private static readonly Color SpaceColor = Color.FromHex("#2b2e35");
    private static readonly Color FloorColor = Color.FromHex("#5d6470");
    private static readonly Color WallColor = Color.FromHex("#b9c0cc");
    private static readonly Color SelfColor = Color.FromHex("#2f7bff");
    private static readonly Color Outline = Color.FromHex("#101010");

    [Dependency] private IResourceCache _cache = default!;

    private readonly Font _font;
    private readonly List<(int X, int Y, int Len, byte Type)> _runs = new();

    private UwMapLayout? _layout;
    private List<UwMapPoint> _points = new();
    private Vector2 _self;
    private Vector2 _offset;
    private float _scale = 1f;

    public UwMapControl()
    {
        IoCManager.InjectDependencies(this);

        _font = new VectorFont(_cache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-Bold.ttf"), 16);

        RectClipContent = true;
        MinSize = new Vector2(440, 440);
        HorizontalExpand = true;
        VerticalExpand = true;
    }

    public void SetLayout(UwMapLayout layout)
    {
        _layout = layout;
        _runs.Clear();

        for (var y = 0; y < layout.Height; y++)
        {
            var x = 0;
            while (x < layout.Width)
            {
                var type = layout.Tiles[y * layout.Width + x];
                if (type == UwMapTile.Empty)
                {
                    x++;
                    continue;
                }

                var start = x;
                while (x < layout.Width && layout.Tiles[y * layout.Width + x] == type)
                    x++;

                _runs.Add((start, y, x - start, type));
            }
        }
    }

    public void SetState(Vector2 self, List<UwMapPoint> points)
    {
        _self = self;
        _points = points;
    }

    private bool UpdateTransform()
    {
        if (_layout == null || _layout.Width <= 0 || _layout.Height <= 0)
            return false;

        var size = PixelSize;
        _scale = MathF.Min(size.X / _layout.Width, size.Y / _layout.Height);
        _offset = new Vector2(
            (size.X - _layout.Width * _scale) / 2f,
            (size.Y - _layout.Height * _scale) / 2f);

        return _scale > 0f;
    }

    private Vector2 TileToScreen(Vector2 t)
    {
        return _offset + new Vector2(
            (t.X - _layout!.Origin.X) * _scale,
            (_layout.Origin.Y + _layout.Height - t.Y) * _scale);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        handle.DrawRect(UIBox2.FromDimensions(Vector2.Zero, PixelSize), Background);

        if (!UpdateTransform())
            return;

        handle.DrawRect(
            UIBox2.FromDimensions(_offset, new Vector2(_layout!.Width * _scale, _layout.Height * _scale)),
            SpaceColor);

        foreach (var (rx, ry, len, type) in _runs)
        {
            var left = MathF.Floor(_offset.X + rx * _scale);
            var right = MathF.Ceiling(_offset.X + (rx + len) * _scale);
            var bottom = MathF.Ceiling(_offset.Y + (_layout.Height - ry) * _scale);
            var top = MathF.Floor(_offset.Y + (_layout.Height - ry - 1) * _scale);
            handle.DrawRect(new UIBox2(left, top, right, bottom), type == UwMapTile.Wall ? WallColor : FloorColor);
        }

        var pointRadius = MathF.Max(9f, _scale * 1.6f);
        foreach (var point in _points)
        {
            var pos = TileToScreen(point.Pos);
            handle.DrawCircle(pos, pointRadius + 2f, Outline);
            handle.DrawCircle(pos, pointRadius, UwColors.Of(point.Owner));

            var textPos = pos - new Vector2(pointRadius * 0.4f, pointRadius * 0.95f);
            handle.DrawString(_font, textPos, point.Name, Outline);
        }

        var selfRadius = MathF.Max(3f, _scale * 0.9f);
        var self = TileToScreen(_self);
        handle.DrawCircle(self, selfRadius + 2f, Color.White);
        handle.DrawCircle(self, selfRadius, SelfColor);
    }
}

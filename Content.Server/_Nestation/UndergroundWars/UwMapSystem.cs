// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Doors.Components;
using Content.Shared.GameTicking;
using Content.Shared.Popups;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwMapSystem : EntitySystem
{
    private const int MaxGridSide = 512;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan LayoutInterval = TimeSpan.FromSeconds(5);

    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private UwTeamSystem _team = default!;
    [Dependency] private UwRoundSystem _round = default!;

    private readonly Dictionary<ICommonSession, EntityUid> _subs = new();
    private readonly Dictionary<EntityUid, UwMapLayout> _layouts = new();

    private Type? _airtightType;
    private TimeSpan _nextUpdate;
    private TimeSpan _nextLayout;

    public override void Initialize()
    {
        base.Initialize();

        if (_factory.TryGetRegistration("Airtight", out var airtight))
            _airtightType = airtight.Type;

        SubscribeLocalEvent<UwMapUserComponent, OpenUwMapEvent>(OnOpen);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _subs.Clear();
            _layouts.Clear();
        });

        SubscribeNetworkEvent<UwMapClosedEvent>(OnClosed);
    }

    private void OnOpen(Entity<UwMapUserComponent> ent, ref OpenUwMapEvent args)
    {
        if (args.Handled)
            return;

        var user = args.Performer;
        if (!_players.TryGetSessionByEntity(user, out var session))
            return;

        args.Handled = true;

        if (_subs.ContainsKey(session))
        {
            CloseFor(session);
            return;
        }

        if (_team.GetTeam(user) == UwTeam.None)
            return;

        var gridUid = Transform(user).GridUid;
        if (gridUid == null || !TryComp<MapGridComponent>(gridUid, out var grid))
        {
            _popup.PopupEntity(Loc.GetString("uw-map-no-grid"), user, user);
            return;
        }

        var layout = BuildLayout(gridUid.Value, grid);
        if (layout == null)
        {
            _popup.PopupEntity(Loc.GetString("uw-map-no-grid"), user, user);
            return;
        }

        _layouts[gridUid.Value] = layout;
        _subs[session] = gridUid.Value;

        RaiseNetworkEvent(new UwMapOpenEvent(layout), session);
    }

    private void OnClosed(UwMapClosedEvent msg, EntitySessionEventArgs args)
    {
        _subs.Remove(args.SenderSession);
    }

    private void CloseFor(ICommonSession session)
    {
        if (_subs.Remove(session) && session.Status == SessionStatus.InGame)
            RaiseNetworkEvent(new UwMapCloseEvent(), session);
    }

    public override void Update(float frameTime)
    {
        if (_subs.Count == 0)
            return;

        var now = _timing.CurTime;

        if (now >= _nextLayout)
        {
            _nextLayout = now + LayoutInterval;
            RefreshLayouts();
        }

        if (now >= _nextUpdate)
        {
            _nextUpdate = now + UpdateInterval;
            SendUpdates();
        }
    }

    private void RefreshLayouts()
    {
        var grids = new HashSet<EntityUid>(_subs.Values);
        foreach (var gridUid in grids)
        {
            if (!TryComp<MapGridComponent>(gridUid, out var grid))
                continue;

            var fresh = BuildLayout(gridUid, grid);
            if (fresh == null)
                continue;

            if (_layouts.TryGetValue(gridUid, out var old) && old.SameAs(fresh))
                continue;

            _layouts[gridUid] = fresh;

            foreach (var (session, g) in _subs)
            {
                if (g == gridUid && session.Status == SessionStatus.InGame)
                    RaiseNetworkEvent(new UwMapLayoutEvent(fresh), session);
            }
        }
    }

    private void SendUpdates()
    {
        var pointsByGrid = new Dictionary<EntityUid, List<UwMapPoint>>();

        foreach (var (session, grid) in _subs.ToArray())
        {
            if (session.Status != SessionStatus.InGame
                || session.AttachedEntity is not { } user
                || _team.GetTeam(user) == UwTeam.None
                || !Exists(grid))
            {
                CloseFor(session);
                continue;
            }

            if (!pointsByGrid.TryGetValue(grid, out var points))
            {
                points = CollectPoints(grid);
                pointsByGrid[grid] = points;
            }

            var self = Vector2.Transform(
                _transform.GetWorldPosition(Transform(user)),
                _transform.GetInvWorldMatrix(grid));

            RaiseNetworkEvent(new UwMapUpdateEvent(self, points), session);
        }
    }

    private List<UwMapPoint> CollectPoints(EntityUid grid)
    {
        var points = new List<UwMapPoint>();
        var inv = _transform.GetInvWorldMatrix(grid);

        var query = EntityQueryEnumerator<UwFlagComponent, TransformComponent>();
        while (query.MoveNext(out _, out var flag, out var xform))
        {
            if (xform.GridUid != grid || flag.Stage != _round.Stage)
                continue;

            var local = Vector2.Transform(_transform.GetWorldPosition(xform), inv);
            points.Add(new UwMapPoint(flag.Point, local, flag.OwnerTeam));
        }

        return points;
    }

    private bool IsWall(EntityUid uid)
    {
        if (HasComp<DoorComponent>(uid))
            return false;

        if (HasComp<OccluderComponent>(uid))
            return true;

        return _airtightType != null && HasComp(uid, _airtightType);
    }

    private UwMapLayout? BuildLayout(EntityUid gridUid, MapGridComponent grid)
    {
        var aabb = grid.LocalAABB;
        var minX = (int) MathF.Floor(aabb.Left);
        var minY = (int) MathF.Floor(aabb.Bottom);
        var maxX = (int) MathF.Ceiling(aabb.Right);
        var maxY = (int) MathF.Ceiling(aabb.Top);
        var w = maxX - minX;
        var h = maxY - minY;

        if (w <= 0 || h <= 0 || w > MaxGridSide || h > MaxGridSide)
            return null;

        var tiles = new byte[w * h];

        foreach (var tileRef in _map.GetAllTiles(gridUid, grid))
        {
            var idx = tileRef.GridIndices;
            var x = idx.X - minX;
            var y = idx.Y - minY;
            if (x < 0 || y < 0 || x >= w || y >= h)
                continue;

            var type = UwMapTile.Floor;
            var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, idx);
            while (anchored.MoveNext(out var ent))
            {
                if (IsWall(ent.Value))
                {
                    type = UwMapTile.Wall;
                    break;
                }
            }

            tiles[y * w + x] = type;
        }

        return new UwMapLayout
        {
            Origin = new Vector2i(minX, minY),
            Width = w,
            Height = h,
            Tiles = tiles,
        };
    }
}

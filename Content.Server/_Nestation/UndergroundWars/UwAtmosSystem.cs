// Nestation New City CC BY-NC 3.0
using Content.Server.Atmos.EntitySystems;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwAtmosSystem : EntitySystem
{
    private const int BatchSize = 1500;
    private const float MinPressure = 92f;
    private const float MinOxygenRatio = 0.9f;

    private static readonly TimeSpan Step = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan Scan = TimeSpan.FromSeconds(10);

    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly List<Vector2i> _tiles = new();
    private EntityUid? _grid;
    private int _cursor;
    private TimeSpan _nextStep;
    private TimeSpan _nextScan;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _nextStep)
            return;

        _nextStep = now + Step;

        if (now >= _nextScan || _grid == null || TerminatingOrDeleted(_grid))
        {
            _nextScan = now + Scan;
            FindGrid();
        }

        if (_grid is not { } grid || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return;

        if (_cursor >= _tiles.Count)
        {
            _tiles.Clear();
            foreach (var tile in _map.GetAllTiles(grid, mapGrid))
            {
                if (!tile.Tile.IsEmpty)
                    _tiles.Add(tile.GridIndices);
            }

            _cursor = 0;
        }

        var end = Math.Min(_cursor + BatchSize, _tiles.Count);
        for (var i = _cursor; i < end; i++)
        {
            Refill(grid, _tiles[i]);
        }

        _cursor = end;
    }

    private void FindGrid()
    {
        var query = EntityQueryEnumerator<UwSpawnMarkerComponent, TransformComponent>();
        if (query.MoveNext(out _, out _, out var xform))
        {
            if (xform.GridUid != _grid)
            {
                _grid = xform.GridUid;
                _tiles.Clear();
                _cursor = 0;
            }

            return;
        }

        _grid = null;
    }

    private void Refill(EntityUid grid, Vector2i tile)
    {
        var entity = new Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>(grid, null, null);
        var air = _atmos.GetTileMixture(entity, null, tile);

        if (air == null || air.Immutable)
            return;

        var oxygenMin = Atmospherics.OxygenMolesStandard * MinOxygenRatio;
        if (air.Pressure >= MinPressure && air.GetMoles(Gas.Oxygen) >= oxygenMin)
            return;

        for (var gas = 0; gas < Atmospherics.TotalNumberOfGases; gas++)
        {
            air.SetMoles(gas, 0f);
        }

        air.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
        air.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
        air.Temperature = Atmospherics.T20C;

        _atmos.GetTileMixture(entity, null, tile, true);
    }
}

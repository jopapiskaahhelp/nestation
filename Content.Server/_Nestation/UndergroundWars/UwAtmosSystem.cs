// Nestation New City CC BY-NC 3.0
using Content.Server.Atmos.EntitySystems;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwAtmosSystem : EntitySystem
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private IGameTiming _timing = default!;

    private TimeSpan _next;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _next)
            return;

        _next = now + Interval;

        var query = EntityQueryEnumerator<UwSpawnMarkerComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapUid is { } map && !HasComp<UwNoAtmosComponent>(map))
                Disable(map);
        }
    }

    private void Disable(EntityUid map)
    {
        EnsureComp<UwNoAtmosComponent>(map);

        var air = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
        air.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
        air.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
        _atmos.SetMapAtmosphere(map, false, air);

        var grids = new List<EntityUid>();
        var query = EntityQueryEnumerator<GridAtmosphereComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapUid == map)
                grids.Add(uid);
        }

        foreach (var grid in grids)
        {
            RemComp<GridAtmosphereComponent>(grid);
        }
    }
}

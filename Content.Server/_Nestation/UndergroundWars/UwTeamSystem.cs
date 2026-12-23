// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Actions;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwTeamSystem : EntitySystem
{
    public const string KpdContainer = "uw_kpd";

    private static readonly EntProtoId DeepKpd = "UwKpdDeep";
    private static readonly EntProtoId SurfaceKpd = "UwKpdSurface";
    private static readonly EntProtoId MapAction = "ActionUwMap";

    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedActionsSystem _actions = default!;

    public UwTeam GetTeam(EntityUid mob)
    {
        if (!_container.TryGetContainer(mob, KpdContainer, out var container))
            return UwTeam.None;

        foreach (var ent in container.ContainedEntities)
        {
            if (TryComp<UwKpdComponent>(ent, out var kpd))
                return kpd.Team;
        }

        return UwTeam.None;
    }

    public bool GiveKpd(EntityUid mob, UwTeam team)
    {
        if (team == UwTeam.None || TerminatingOrDeleted(mob))
            return false;

        var container = _container.EnsureContainer<ContainerSlot>(mob, KpdContainer);
        _container.CleanContainer(container);

        var kpd = Spawn(team == UwTeam.Deep ? DeepKpd : SurfaceKpd, Transform(mob).Coordinates);
        if (!_container.Insert(kpd, container))
        {
            Del(kpd);
            return false;
        }

        var user = EnsureComp<UwMapUserComponent>(mob);
        if (user.ActionEntity == null || !Exists(user.ActionEntity))
            _actions.AddAction(mob, ref user.ActionEntity, MapAction);

        return true;
    }
}

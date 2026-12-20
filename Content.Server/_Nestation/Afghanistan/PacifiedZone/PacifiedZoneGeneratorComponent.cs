// Nestation New City CC BY-NC 3.0
// Adapted from Afgan14 (taken from Afgan14; original license applies).
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._Nestation.Afghanistan.PacifiedZone;

/// <summary>
/// Pacifies every humanoid in <see cref="Radius"/> tiles, so nobody can attack inside the zone.
/// </summary>
[RegisterComponent]
public sealed partial class PacifiedZoneGeneratorComponent : Component
{
    [ViewVariables]
    public List<EntityUid> TrackedEntities = new();

    [ViewVariables]
    public TimeSpan NextUpdate;

    [DataField]
    public TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    [DataField]
    public int Radius = 5;

    /// <summary>
    /// Players with one of these jobs are not pacified by the zone.
    /// </summary>
    [DataField]
    public List<ProtoId<JobPrototype>> ImmuneRoles = new();
}

/// <summary>
/// Marks an entity as being pacified by a zone (as opposed to being pacified some other way).
/// </summary>
[RegisterComponent]
public sealed partial class PacifiedByZoneComponent : Component
{
}

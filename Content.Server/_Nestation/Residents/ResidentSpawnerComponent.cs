// Nestation New City CC BY-NC 3.0
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._Nestation.Residents;

[RegisterComponent]
public sealed partial class ResidentSpawnerComponent : Component
{
    [DataField]
    public List<string> Routes = new() { "hallway" };

    [DataField]
    public bool Shuffle;

    [DataField]
    public bool Cadet;

    [DataField]
    public int Count = 4;

    [DataField]
    public float Radius = 2f;

    [DataField]
    public float Interval = 20f;

    [DataField]
    public bool Respawn = true;

    [DataField]
    public ProtoId<JobPrototype> Job = "Passenger";

    [DataField]
    public Dictionary<string, float> Species = new()
    {
        { "Human", 55f },
        { "Dwarf", 7f },
        { "Moth", 6f },
        { "Reptilian", 8f },
        { "Vulpkanin", 6f },
        { "Tajaran", 6f },
        { "Diona", 4f },
        { "SlimePerson", 4f },
        { "Arachnid", 3f },
        { "Vox", 1f },
    };

    public TimeSpan NextSpawn;
    public int TotalSpawned;
    public HashSet<EntityUid> Spawned = new();
}

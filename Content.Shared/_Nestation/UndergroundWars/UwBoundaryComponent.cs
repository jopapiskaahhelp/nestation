// Nestation New City CC BY-NC 3.0
namespace Content.Shared._Nestation.UndergroundWars;

[RegisterComponent]
public sealed partial class UwBoundaryComponent : Component
{
    [DataField(required: true)]
    public UwTeam Team;

    [DataField]
    public int Step;
}

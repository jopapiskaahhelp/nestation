// Nestation New City CC BY-NC 3.0
namespace Content.Server._Nestation.Residents;

public enum PrisonerPhase : byte
{
    Transit,
    Serving,
}

[RegisterComponent]
public sealed partial class CadetPrisonerComponent : Component
{
    public EntityUid? Arrester;
    public EntityUid? Handler;
    public PrisonerPhase Phase;
    public bool Cuffed;
    public Robust.Shared.Map.EntityCoordinates? Cell;
    public TimeSpan Since;
    public TimeSpan ReleaseAt;
    public TimeSpan OrphanSince;
}

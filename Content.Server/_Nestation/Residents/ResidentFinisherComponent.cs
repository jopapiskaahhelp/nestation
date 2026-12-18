// Nestation New City CC BY-NC 3.0
namespace Content.Server._Nestation.Residents;

[RegisterComponent]
public sealed partial class ResidentFinisherComponent : Component
{
    public EntityUid Partner;
    public TimeSpan Until;
    public bool Invulnerable = true;
}

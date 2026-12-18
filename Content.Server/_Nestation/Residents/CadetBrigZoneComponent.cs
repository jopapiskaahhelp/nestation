// Nestation New City CC BY-NC 3.0
namespace Content.Server._Nestation.Residents;

public enum CadetBrigZoneKind : byte
{
    Seat,
    Exit,
}

[RegisterComponent]
public sealed partial class CadetBrigZoneComponent : Component
{
    [DataField]
    public CadetBrigZoneKind Kind = CadetBrigZoneKind.Seat;

    [DataField]
    public float Radius = 3f;
}

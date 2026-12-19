using System.Numerics;

namespace Content.Shared._Nestation.PitBike;

[RegisterComponent]
public sealed partial class PitBikeSeatsComponent : Component
{
    [DataField]
    public List<Vector2> Offsets = new()
    {
        new Vector2(0f, -0.10f),
        new Vector2(0.01f, 0.12f),
        new Vector2(0.02f, 0.32f),
        new Vector2(0.03f, 0.52f),
    };
}

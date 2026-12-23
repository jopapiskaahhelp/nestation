// Nestation New City CC BY-NC 3.0
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[Serializable, NetSerializable]
public enum UwTeam : byte
{
    None,
    Deep,
    Surface,
}

[Serializable, NetSerializable]
public enum UwFlagState : byte
{
    Down,
    Raising,
    Raised,
    Lowering,
}

public static class UwColors
{
    public static readonly Color Neutral = Color.FromHex("#ececec");
    public static readonly Color Deep = Color.FromHex("#6b4a8f");
    public static readonly Color Surface = Color.FromHex("#c0702b");

    public static Color Of(UwTeam team)
    {
        return team switch
        {
            UwTeam.Deep => Deep,
            UwTeam.Surface => Surface,
            _ => Neutral,
        };
    }
}

[Serializable, NetSerializable]
public enum UwFlagLayers : byte
{
    Pole,
    Cloth,
}

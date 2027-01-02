// Nestation New City CC BY-NC 3.0
using Robust.Shared.Audio;

namespace Content.Shared._Nestation.UndergroundWars;

public static class UwSounds
{
    public static SoundSpecifier Of(string name)
    {
        return new SoundPathSpecifier($"/Audio/_Nestation/UndergroundWars/{name}.ogg");
    }
}

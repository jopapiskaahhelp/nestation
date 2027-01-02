// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.UndergroundWars;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwSoundSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;

    public void Music(string textKey, bool roundEnd)
    {
        var name = textKey.Replace("uw-outro-", string.Empty).Replace("-1", string.Empty).Replace('-', '_');
        if (roundEnd && name.EndsWith("_breach", StringComparison.Ordinal))
            name += "_end";

        Global($"music_{name}");
    }

    public void Global(string name, float volume = 0f)
    {
        _audio.PlayGlobal(UwSounds.Of(name), Filter.Broadcast(), true, AudioParams.Default.WithVolume(volume));
    }

    public EntityUid? At(string name, EntityUid uid, float range = 15f)
    {
        return _audio.PlayPvs(UwSounds.Of(name), uid, AudioParams.Default.WithMaxDistance(range))?.Entity;
    }

    public void Spot(string name, EntityCoordinates coordinates, float range = 15f)
    {
        _audio.PlayPvs(UwSounds.Of(name), coordinates, AudioParams.Default.WithMaxDistance(range));
    }

    public void Stop(Dictionary<EntityUid, EntityUid?> streams, EntityUid owner)
    {
        if (streams.Remove(owner, out var stream))
            _audio.Stop(stream);
    }
}

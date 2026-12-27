// Nestation New City CC BY-NC 3.0
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[Serializable, NetSerializable]
public sealed class UwBoundaryEvent : EntityEventArgs
{
    public float TimeLeft;
}

[Serializable, NetSerializable]
public sealed class UwOutroEvent : EntityEventArgs
{
    public const float TextStart = 3f;
    public const float TextStep = 7f;

    public string[] Texts = Array.Empty<string>();
    public bool ShowLosses = true;

    public float TextsEnd => TextStart + TextStep * Texts.Length;
    public float Duration => TextsEnd + (ShowLosses ? 12.5f : 2.5f);

    public int DeepLosses;
    public int SurfaceLosses;
}

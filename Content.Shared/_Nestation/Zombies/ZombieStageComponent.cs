// Nestation New City CC BY-NC 3.0
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Nestation.Zombies;

/// <summary>
/// Age of an ordinary zombie: a short frenzy after turning, then normal, then decay.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true), AutoGenerateComponentPause]
public sealed partial class ZombieStageComponent : Component
{
    [DataField, AutoNetworkedField]
    public ZombieStage Stage = ZombieStage.Frenzy;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan TurnedAt;

    /// <summary>
    /// Multipliers on top of the regular zombie speed.
    /// </summary>
    [DataField]
    public float FrenzySpeed = 1.35f;

    [DataField]
    public float DecaySpeed = 0.8f;
}

[Serializable, NetSerializable]
public enum ZombieStage : byte
{
    Frenzy,
    Normal,
    Decay,
}

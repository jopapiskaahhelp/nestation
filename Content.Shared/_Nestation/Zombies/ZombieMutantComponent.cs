// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared.Damage;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Nestation.Zombies;

/// <summary>
/// A zombie that mutated into a big brute. Not affected by <see cref="ZombieStageComponent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true), AutoGenerateComponentPause]
public sealed partial class ZombieMutantComponent : Component
{
    /// <summary>
    /// True while the transformation animation is playing.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Mutating = true;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan MutationStart;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan MutationEnd;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextRoar;

    [DataField]
    public TimeSpan RoarInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Every .ogg/.wav dropped into this folder is a roar variant.
    /// </summary>
    [DataField]
    public string RoarFolder = "/Audio/_Nestation/Mutant/Roars/";

    [DataField]
    public EntProtoId LeapAction = "ActionZombieMutantDash";

    /// <summary>
    /// In tiles, in the direction the mutant is facing.
    /// </summary>
    [DataField]
    public float LeapDistance = 3f;

    /// <summary>
    /// Multiplier on top of the regular zombie speed.
    /// </summary>
    [DataField]
    public float SpeedModifier = 1.15f;

    // Roughly 60% of a leviathing (1000 hp, 75 damage).
    [DataField]
    public int CriticalThreshold = 500;

    [DataField]
    public int DeadThreshold = 600;

    [DataField]
    public DamageSpecifier Damage = new()
    {
        DamageDict = new()
        {
            { "Blunt", 25 },
            { "Slash", 10 },
            { "Structural", 40 },
        },
    };

    [DataField]
    public float AttackRate = 0.8f;

    [DataField]
    public float AttackRange = 1.6f;

    [DataField]
    public float StaminaThreshold = 300f;

    /// <summary>
    /// Has to stay below 0.5 so the mutant still fits through doors.
    /// </summary>
    [DataField]
    public float BodyRadius = 0.45f;

    [DataField]
    public float BodyDensity = 300f;

    [DataField, AutoNetworkedField]
    public float SpriteScale = 2f;

    // Client-side only.
    public Vector2? OriginalScale;
    public Vector2? OriginalOffset;
}

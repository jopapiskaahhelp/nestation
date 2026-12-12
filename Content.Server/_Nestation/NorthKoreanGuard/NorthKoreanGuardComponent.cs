// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server._Nestation.NorthKoreanGuard;

public enum NorthKoreanGuardState : byte
{
    Post,
    Build,
    Fight,
    Cover,
    Evade,
    Return,
}

public sealed class NorthKoreanGuardProvocation
{
    public bool Warned;
    public bool Hostile;
    public bool InZone;
    public int Approaches;
    public TimeSpan WarnedAt;
    public TimeSpan LastNear;
}

[RegisterComponent]
public sealed partial class NorthKoreanGuardComponent : Component
{
    [DataField]
    public EntProtoId GunProto = "WeaponRifleAkNorthKoreanGuard";

    [DataField]
    public EntProtoId FortificationProto = "NorthKoreanGuardBarricade";

    [DataField]
    public string WarnMessage = "north-korean-guard-warn";

    [DataField]
    public float WarnRange = 2f;

    [DataField]
    public float ClearRange = 3f;

    [DataField]
    public float ThreatRange = 16f;

    [DataField]
    public float WarnGrace = 3f;

    [DataField]
    public float LoiterLimit = 10f;

    [DataField]
    public float ForgetAfter = 30f;

    [DataField]
    public int MaxApproaches = 2;

    [DataField]
    public float CalmDownTime = 12f;

    [DataField]
    public float FortifyDistance = 3f;

    [DataField]
    public float BuildTime = 1.8f;

    [DataField]
    public float AimDelay = 0.42f;

    [DataField]
    public float ShotGapMin = 0.2f;

    [DataField]
    public float ShotGapMax = 0.34f;

    [DataField]
    public int MagSize = 28;

    [DataField]
    public float ReloadTime = 2.4f;

    [DataField]
    public int MedCharges = 1;

    [DataField]
    public int FragGrenades = 1;

    public NorthKoreanGuardState State;

    public bool HasPost;
    public EntityCoordinates PostCoords;
    public Angle PostAngle;

    public EntityUid? Target;
    public EntityUid? AimingAt;
    public EntityUid? Gun;
    public bool FightingMarine;

    public TimeSpan NextScan;
    public TimeSpan LastDanger;
    public TimeSpan LastDamaged;
    public TimeSpan NextShot;
    public TimeSpan AimReadyAt;
    public TimeSpan BurstPauseUntil;
    public int BurstLeft;

    // Magazine & reload
    public int MagAmmo = 28;
    public TimeSpan ReloadUntil;

    // Tactical posture, cover, suppressive fire & self-aid
    public bool TacticalProne;
    public TimeSpan ProneUntil;
    public TimeSpan SelfAidUntil;
    public TimeSpan NextSelfAidAt;
    public int MedsLeft = 1;
    public Vector2? CoverPos;
    public Vector2? PeekPos;
    public bool IsPeeking;
    public TimeSpan PeekUntil;
    public TimeSpan CoverHoldUntil;
    public Vector2? LastKnownThreat;
    public TimeSpan LastSeenThreat;
    public Vector2 TrackedVel;
    public TimeSpan NextBackupCall;
    public TimeSpan NextSectorScan;
    public int FragsLeft = 1;
    public TimeSpan NextGrenadeAt;
    public EntityUid? ZeroedTarget;
    public int ConsecutiveShotsOnTarget;
    public TimeSpan SuppressUntil;
    public bool SmokeBlindTarget;

    public bool Building;
    public TimeSpan BuildDoneAt;

    public EntityCoordinates? NestFire;
    public List<EntityCoordinates> NestSlots = new();
    public List<EntityUid?> NestBuilt = new();

    public Dictionary<EntityUid, NorthKoreanGuardProvocation> Provocations = new();

    public Vector2 MoveDir;
    public Vector2 CommitDir;
    public Vector2 EscapeDir;
    public TimeSpan EscapeUntil;
    public TimeSpan NextOpen;
    public bool WasMoving;
    public new bool Running = true;
    public Vector2 LastPos;
    public TimeSpan NextStuckCheck;
    public int StuckCount;
}

[RegisterComponent]
public sealed partial class NorthKoreanGuardFortificationComponent : Component
{
    public EntityUid Guard;
}

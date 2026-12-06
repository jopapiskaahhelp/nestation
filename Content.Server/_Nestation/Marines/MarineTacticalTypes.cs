// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Robust.Shared.Map;

namespace Content.Server._Nestation.Marines;

public enum MarineRole : byte
{
    Auto,
    Rifleman,
    Breacher,
    Assault,
    Marksman,
    Gunner,
    Officer,
    Elite,
    Medic,
    Engineer,
    Police,
}

public enum MarineTacticalMode : byte
{
    Advance,
    Hold,
    InCover,
    PeekFire,
    Flank,
    PincerFlank,
    Ambush,
    Overwatch,
    BuildingClear,
    EscortVehicle,
    EscortCommander,
    GuardEmplacement,
    Suppress,
    BoundMove,
    BoundCover,
    Retreat,
    Reload,
    SelfAid,
    MedicDrag,
    MedicRescue,
    EvadeHazard,
    RemanEmplacement,
    FollowPlayer,
    PlayerHold,
    PlayerAttack,
    CounterAttack,
    Gather,
    Raise,
    Hunt,
    BuildStrongpoint,
}

public enum MarineSquadOrder : byte
{
    Advance,
    BoundingOverwatch,
    FlankLeft,
    FlankRight,
    PincerAttack,
    Assault,
    Ambush,
    HoldSector,
    GuardEmplacement,
    ReinforceSector,
    QrfCounterAttack,
    TacticalRetreat,
    DefendReactor,
    EscortVehicle,
    EscortCommander,
    SupportPlayer,
    PlayerFollow,
    PlayerAttack,
    PlayerHold,
    PlayerSuppress,
    DeepInfiltrate,
    HoldStrongpoint,
}

public enum MarineSquadRole : byte
{
    MainAssault,      // Center highway vanguard / frontline shield
    WestFlank,        // Western avenue & reactor road flanker / ambush
    EastFlank,        // Eastern avenue & Flag 3 flanker / strike
    RearInfiltrate,   // Deep rear infiltration / flag recapture behind enemy lines
    EngineerSupport,  // Build sandbag strongpoint + hold crossroads + fire support
    MobileReserve,    // Player support / QRF / guarding captured flags
}

public enum PlayerCommandKind : byte
{
    None,
    Follow,
    Attack,
    Hold,
    Smoke,
    Grenade,
    Suppress,
    Medic,
    Release,
}

public enum TacticalHazardKind : byte
{
    Grenade,
    Rocket,
    Mortar,
    Flare,
    Vehicle,
    Reactor,
}

public enum TacticalCommsKind : byte
{
    Contact,
    ContactHeavy,
    Suppressed,
    Suppressing,
    Flanking,
    PincerMove,
    Reloading,
    ThrowFrag,
    ThrowFlash,
    ThrowSmoke,
    HazardGrenade,
    HazardStrike,
    HazardMortar,
    HazardVehicle,
    HazardReactor,
    WoundedSelf,
    MedicComing,
    MedicDragStart,
    MedicDone,
    MedicEmpty,
    OrderAttack,
    OrderFlank,
    OrderHold,
    OrderRetreat,
    OrderSmoke,
    OfficerFocus,
    OfficerMortar,
    AmbushReady,
    AmbushSpring,
    QrfMoving,
    CqbBreach,
    AcvEscort,
    MgEvade,
    BoundMove,
    BoundCover,
    ManDown,
    RemanMg,
    FlagPush,
    GuardBackup,
    PlayerAckFollow,
    PlayerAckAttack,
    PlayerAckHold,
    PlayerAckSmoke,
    PlayerAckGrenade,
    PlayerAckSuppress,
    PlayerAckMedic,
    PlayerAckRelease,
    BreachPlant,
    BreachClear,
    CommanderOrderNorth,
    CommanderOrderSouth,
    CommanderMortarSouth,
    CommanderKilled,
    CommanderPromoted,
    MapOrderAck,
    FlagRecaptureNorth,
    WingmanCover,
    PryingDoor,
    EngineerBuildStart,
    EngineerBuildDone,
    Shellshock,
    WoundedCry,
    IllumFlare,
    FallbackToStrongpoint,
}

public readonly record struct PlayerTacticalMapStrokeEvent(
    EntityUid Officer,
    MapId Map,
    byte Color,
    Vector2 WorldStart,
    Vector2 WorldEnd);

public sealed class TacticalContact
{
    public EntityUid Target;
    public MapId Map;
    public Vector2 Position;
    public Vector2 Velocity;
    public TimeSpan LastSeen;
    public TimeSpan FirstSeen;
    public float ThreatScore;
    public bool IsPlayer;
    public bool IsEmplacement;
    public bool IsElite;
    public EntityUid SpottedBy;
}

public struct AcousticEvent
{
    public Vector2 Position;
    public MapId Map;
    public string Team;
    public float Loudness;
    public TimeSpan Time;
    public bool IsExplosion;
}

public struct TacticalHazard
{
    public EntityUid Source;
    public MapId Map;
    public Vector2 Position;
    public Vector2 Velocity;
    public float Radius;
    public TacticalHazardKind Kind;
    public TimeSpan DetectedAt;
}

public sealed class ActiveMortarSalvo
{
    public string Team = "north";
    public MapId Map;
    public Vector2 Center;
    public EntityUid? Caller;
    public EntityUid? FlareUid;
    public TimeSpan StartedAt;
    public TimeSpan NextShellAt;
    public int ShellsRemaining;
    public bool WhistlePlayed;
}

public sealed class ActiveBreachCharge
{
    public EntityUid ChargeUid;
    public EntityUid TargetObstacle;
    public EntityUid? Planter;
    public MapId Map;
    public Vector2 Position;
    public TimeSpan DetonateAt;
    public TimeSpan NextBeepAt;
}

public sealed class FieldStrongpoint
{
    public int Id;
    public string Team = "south";
    public MapId Map;
    public Vector2 Center;
    public Vector2 FacingDir;
    public Vector2 BehindPos;
    public TimeSpan CreatedAt;
    public EntityUid? Builder;
    public EntityUid? LightUid;
    public List<EntityUid> Barricades = new();
}

public struct CoverSolution
{
    public Vector2 CoverPos;
    public Vector2 PeekPos;
    public Vector2 ThreatPos;
    public float Score;
    public bool HasPeek;
    public bool IsIndoor;
}

public sealed class MarineSquad
{
    public int Id;
    public string Team = "south";
    public string MissionId = "dday";
    public string Callsign = "АЛЬФА";
    public MarineSquadRole SquadRole = MarineSquadRole.MainAssault;
    public int RouteStage;
    public int AssignedFlagOrder = -1;
    public MapId Map;
    public EntityUid? Leader;
    public List<EntityUid> Members = new();

    public MarineSquadOrder Order = MarineSquadOrder.Advance;
    public Vector2 Anchor;
    public Vector2 ObjectivePos;
    public Vector2? ThreatPos;
    public EntityUid? PrimaryThreat;
    public EntityUid? FocusTarget;
    public TimeSpan FocusUntil;
    public EntityUid? SupportedPlayer;
    public EntityUid? EscortVehicle;
    public EntityUid? EscortCommander;
    public EntityUid? GuardedEmplacement;

    // Player command override on this squad
    public EntityUid? PlayerCommander;
    public PlayerCommandKind PlayerOrder;
    public Vector2 PlayerOrderPos;
    public Vector2 PlayerOrderDir;
    public TimeSpan PlayerOrderUntil;

    // Ambush & Pincer coordination
    public bool AmbushArmed;
    public TimeSpan AmbushSpringAt;
    public int FlankSide = 1;
    public bool BoundPhaseA = true;
    public TimeSpan NextBoundSwitch;
    public TimeSpan NextOrderEval;
    public TimeSpan LastCombat;
    public TimeSpan LastSmokeAt;
    public TimeSpan LastFragAt;
    public TimeSpan LastOrderShout;

    public float Morale = 1f;
    public int InitialSize;
    public int Casualties;
}

public readonly record struct WeaponDoctrine(
    float MinRange,
    float OptimalRange,
    float MaxRange,
    int BurstMin,
    int BurstMax,
    float ShotGap,
    float BurstPauseMin,
    float BurstPauseMax,
    int MagSize,
    float ReloadSeconds,
    bool PrefersProne,
    bool PrefersSuppress,
    bool PrefersClose);

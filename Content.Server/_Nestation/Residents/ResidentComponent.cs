// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared.DoAfter;
using Robust.Shared.Map;

namespace Content.Server._Nestation.Residents;

[RegisterComponent]
public sealed partial class ResidentComponent : Component
{
    public ResidentBio Bio = new();
    public ResidentTrait Traits;
    public float Courage = 0.5f;
    public float Aggression = 0.3f;
    public float Sociability = 0.5f;
    public float Curiosity = 0.4f;
    public float Diligence = 0.5f;
    public float Fear;
    public bool Inquisitive = true;

    public ResidentState State = ResidentState.Idle;
    public bool Walking = true;

    public string Route = string.Empty;
    public bool Shuffle;
    public int RouteOrder = int.MinValue;
    public EntityUid? Waypoint;
    public string Area = "hallway";
    public EntityUid? Spawner;

    public TimeSpan NextThink;
    public TimeSpan CalmUntil;
    public bool AirEscaping;
    public TimeSpan NextAirCheck;
    public TimeSpan AirUntil;
    public TimeSpan AirSafeSince;
    public EntityUid? AirGoal;
    public TimeSpan NextPerceive;
    public TimeSpan NextNeeds;
    public TimeSpan NextPlan;
    public TimeSpan NextSpeech;
    public TimeSpan NextWander;
    public TimeSpan NextFleeRepath;
    public TimeSpan NextSmallTalk;
    public TimeSpan NextCraving;
    public TimeSpan NextUse;
    public TimeSpan NextLean;
    public TimeSpan DwellUntil;
    public TimeSpan PauseUntil;
    public TimeSpan FleeUntil;
    public TimeSpan FightUntil;
    public TimeSpan EatUntil;
    public TimeSpan TravelDeadline;
    public TimeSpan LastDamaged;
    public TimeSpan LastMoved;
    public TimeSpan TaskDeadline;
    public TimeSpan CloseLockerAt;
    public TimeSpan NextDrink;
    public TimeSpan NextCuriosity;
    public TimeSpan SmokingUntil;

    public EntityCoordinates? Goal;
    public EntityUid? Target;
    public EntityUid? OpenedLocker;
    public Vector2? LastPos;
    public Vector2? LeanFace;
    public bool Healing;
    public bool Feeding;
    public TimeSpan NextGear;
    public TimeSpan NextAreaCheck;
    public TimeSpan NextThrow;
    public TimeSpan NextWield;
    public TimeSpan CuffStarted;
    public TimeSpan ResistAt;
    public EntityUid? CuffTarget;
    public EntityUid? PulledBy;
    public HashSet<EntityUid> NoCuff = new();
    public EntityUid? ThrownAt;
    public TimeSpan ThrownAtTime;

    public ResidentTaskKind TaskKind;
    public EntityUid? TaskTarget;
    public string TaskReason = string.Empty;
    public bool SeekingDrink;
    public bool Seated;
    public bool Leaning;

    public float HungerRatio = 1f;
    public float ThirstRatio = 1f;
    public int HungerStage;
    public int ThirstStage;
    public int Allies;
    public string LastSaid = string.Empty;

    public List<ResidentMemory> Memories = new();
    public Dictionary<EntityUid, ResidentRelation> Relations = new();
    public Dictionary<(EntityUid, string), TimeSpan> Cooldowns = new();
    public Dictionary<string, TimeSpan> AvoidAreas = new();
    public Dictionary<EntityUid, TimeSpan> BadEntities = new();
    public Dictionary<EntityUid, TimeSpan> Muted = new();
    public EntityUid? Evading;
    public TimeSpan EvadeUntil;
    public TimeSpan EvadeLast;
    public float EvadeChase;
    public List<ResidentPendingLine> Pending = new();

    public bool ZombieAware;
    public bool ZombieEverSeen;
    public TimeSpan ZombieLastSeen;
    public int ZombieSightings;
    public Dictionary<string, TimeSpan> ZombieAreas = new();
    public SurvivalMode Mode;
    public TimeSpan ModeStarted;
    public TimeSpan ModeUntil;
    public TimeSpan NextAlarm;
    public TimeSpan NextOutbreak;
    public TimeSpan HiddenSince;
    public TimeSpan LastZombieNear;
    public EntityUid? HiddenIn;
    public List<EntityUid> BoltedDoors = new();
    public string RefugeArea = string.Empty;
    public int BarricadePhase;
    public Vector2? Anchor;
    public bool Infected;
    public bool SeeksCure;
    public string NeedArea = string.Empty;
    public int MedbayFails;
    public TimeSpan MedbayBlockedUntil;

    public HashSet<string> Unbreakable = new();
    public HashSet<string> Breakable = new();
    public EntityUid? Smash;
    public string SmashProto = string.Empty;
    public int SmashHits;
    public TimeSpan SmashStarted;
    public Dictionary<EntityUid, TimeSpan> PreyIgnore = new();
    public Vector2? RoamTarget;
    public TimeSpan RoamUntil;
    public TimeSpan NextRoam;
    public Vector2? WatchPos;
    public TimeSpan WatchSince;
    public TimeSpan NextFailReset;
    public EntityUid? StripThief;
    public TimeSpan StripUntil;

    public TimeSpan NextDoorCheck;
    public Dictionary<EntityUid, int> DoorTries = new();
    public DoAfterId? PryDoAfter;
    public bool PryInterrupted;
    public bool PryToolSearched;
    public EntityUid? PryResume;
    public TimeSpan NextInfectedLine;

    public List<KnownLoot> KnownLoot = new();
    public Dictionary<EntityUid, TimeSpan> Explored = new();
    public NeedKind? SearchNeed;
    public int ExploreCount;

    public int StuckLevel;
    public EntityUid? PendingWaypoint;
    public int Detours;
    public bool NeedDetour;
    public Dictionary<EntityUid, int> FailedGoals = new();
    public List<EntityUid> RecentWaypoints = new();

    public EntityUid? Spot;
    public EntityUid? Poi;
    public EntityUid? VaultTable;
    public int VaultTries;
    public TimeSpan VaultUntil;
    public TimeSpan NextSpot;
    public TimeSpan NextPoi;
    public TimeSpan NextBite;
    public TimeSpan SitIntent;
    public TimeSpan IdleSince;

    public EntityUid? Vendor;
    public string VendItem = string.Empty;
    public bool VendForSeat;
    public TimeSpan VendWait;
    public TimeSpan NextBuy;
}

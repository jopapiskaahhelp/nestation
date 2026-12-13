// Nestation New City CC BY-NC 3.0
namespace Content.Server._Nestation.Residents;

[Flags]
public enum ResidentTrait : uint
{
    None = 0,
    Brave = 1 << 0,
    Coward = 1 << 1,
    Aggressive = 1 << 2,
    Peaceful = 1 << 3,
    Friendly = 1 << 4,
    Grumpy = 1 << 5,
    Talkative = 1 << 6,
    Quiet = 1 << 7,
    Greedy = 1 << 8,
    Paranoid = 1 << 9,
    Curious = 1 << 10,
    Lazy = 1 << 11,
    Hardworking = 1 << 12,
    Joker = 1 << 13,
    Pious = 1 << 14,
    Smoker = 1 << 15,
    Drinker = 1 << 16,
}

public enum ResidentState : byte
{
    Idle,
    Travel,
    Dwell,
    Task,
    Observe,
    Flee,
    Fight,
}

public enum ResidentTaskKind : byte
{
    None,
    Pickup,
    Locker,
    Door,
    HideSpot,
    Pry,
}

public enum SurvivalMode : byte
{
    None,
    Arm,
    Defend,
    Barricade,
    Hide,
    Scout,
}

public enum NeedKind : byte
{
    Food,
    Drink,
    Medicine,
    Weapon,
    Cigarette,
    Lighter,
    Alcohol,
    Cuffs,
    Peel,
    WaterBucket,
}

public enum ZombieTactic : byte
{
    Idle,
    Gather,
    Patrol,
    Lurk,
    Investigate,
    Track,
    Stalk,
    Charge,
    Retreat,
}

public enum ResidentWaypointKind : byte
{
    Walk,
    Seat,
    Wall,
}

public enum Stimulus : byte
{
    Seen,
    Attacked,
    FriendAttacked,
    FriendKilled,
    Noise,
    Fire,
    Alert,
    Speech,
    Avoid,
}

public sealed class ResidentMemory
{
    public TimeSpan Time;
    public TimeSpan Last;
    public int Count = 1;
    public string Id = string.Empty;
    public string Text = string.Empty;
    public EntityUid? Subject;
    public string Area = string.Empty;
    public float Weight = 1f;
}

public sealed class ResidentRelation
{
    public string Name = string.Empty;
    public float Affinity;
    public float Fear;
    public int Meetings;
    public TimeSpan FirstMet;
    public TimeSpan LastSeen;
    public List<(TimeSpan At, string Id)> Log = new();
}

public sealed class ResidentBio
{
    public string FirstName = string.Empty;
    public string LastName = string.Empty;
    public string FullName = string.Empty;
    public string SpeciesName = string.Empty;
    public int Age;
    public bool Female;
    public string Origin = string.Empty;
    public string Past = string.Empty;
    public string Hobby = string.Empty;
    public string Fear = string.Empty;
    public string Dream = string.Empty;
    public string Habit = string.Empty;
    public string Backstory = string.Empty;
    public string Short = string.Empty;
}

public sealed class ResidentPendingLine
{
    public TimeSpan At;
    public string Id = string.Empty;
    public string Target = string.Empty;
    public string Item = string.Empty;
    public string Area = string.Empty;
}

public sealed class KnownLoot
{
    public EntityUid Entity;
    public string Category = string.Empty;
    public string Area = string.Empty;
    public bool IsLocker;
    public TimeSpan Seen;
}

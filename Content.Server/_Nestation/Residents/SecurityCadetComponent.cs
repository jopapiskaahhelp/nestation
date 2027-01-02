// Nestation New City CC BY-NC 3.0
using System.Numerics;

namespace Content.Server._Nestation.Residents;

public enum CadetMode : byte
{
    None,
    Warn,
    Approach,
    Disarm,
    Cuff,
    Escort,
    Fire,
    Pursuit,
    Release,
}

public enum CadetIncident : byte
{
    Fight,
    Murder,
    Armed,
    Wanted,
    Explosive,
    Hostile,
    Kill,
}

[RegisterComponent]
public sealed partial class SecurityCadetComponent : Component
{
    public EntityUid? Gun;
    public int Shots;
    public bool Reloading;
    public bool EndAfterReload;
    public TimeSpan ReloadUntil;
    public TimeSpan NextShot;
    public TimeSpan HolsterAt;
    public TimeSpan NextGunCheck;

    public List<string> Zones = new();
    public int ZoneIndex;
    public TimeSpan NextZoneSwitch;

    public CadetMode Mode;
    public CadetIncident Incident;
    public EntityUid? Offender;
    public TimeSpan ModeStarted;
    public TimeSpan ModeDeadline;
    public TimeSpan ArrestStarted;
    public TimeSpan WarnAt;
    public TimeSpan ObeyAt;
    public bool ObeyRolled;
    public bool Contact;
    public bool Resists;
    public bool ResistRolled;
    public int CuffTries;
    public TimeSpan CuffStarted;
    public TimeSpan NextShout;
    public TimeSpan NextRepath;
    public TimeSpan NextExplosiveScan;
    public TimeSpan NextWantedScan;
    public TimeSpan EscapeSince;

    public TimeSpan PursuitStarted;
    public TimeSpan PursuitFireAt;
    public TimeSpan PursuitGiveUp;
    public TimeSpan LastSeen;
    public TimeSpan LostSince;
    public TimeSpan StillSince;
    public TimeSpan SampleAt;
    public Vector2? LastKnown;
    public Vector2? SamplePos;

    public int Pursuits;
    public bool Fortified;
    public bool Searched;
    public EntityUid? MarchGrid;
    public Robust.Shared.Maths.Vector2i MarchGoal;
    public List<Robust.Shared.Maths.Vector2i> MarchPath = new();
    public TimeSpan NextMarchPath;
}

// Nestation New City CC BY-NC 3.0
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._Nestation.UndergroundWars;

[Serializable, NetSerializable]
public enum UwPhase : byte
{
    Capture,
    Assault,
    Ended,
    Transition,
    Siege,
}

[Serializable, NetSerializable]
public sealed class UwHudFlag
{
    public string Point = string.Empty;
    public UwTeam Owner;
    public UwTeam Actor;
    public UwFlagState State;
    public float Progress;

    public UwHudFlag()
    {
    }

    public UwHudFlag(string point, UwTeam owner, UwTeam actor, UwFlagState state, float progress)
    {
        Point = point;
        Owner = owner;
        Actor = actor;
        State = state;
        Progress = progress;
    }
}

[Serializable, NetSerializable]
public sealed class UwHudStateEvent : EntityEventArgs
{
    public UwPhase Phase;
    public UwTeam Team;
    public UwTeam Attacker;
    public int DeepScore;
    public int SurfaceScore;
    public int WinScore;
    public List<UwHudFlag> Flags;
    public float TimeLeft;
    public UwStage Stage;
    public int Step;
    public bool KingExposed;

    public UwHudStateEvent(UwPhase phase, UwTeam team, UwTeam attacker, int deepScore, int surfaceScore, int winScore, List<UwHudFlag> flags, float timeLeft)
    {
        Phase = phase;
        Team = team;
        Attacker = attacker;
        DeepScore = deepScore;
        SurfaceScore = surfaceScore;
        WinScore = winScore;
        Flags = flags;
        TimeLeft = timeLeft;
    }
}

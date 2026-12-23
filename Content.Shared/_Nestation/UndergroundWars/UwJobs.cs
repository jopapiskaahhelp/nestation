// Nestation New City CC BY-NC 3.0
namespace Content.Shared._Nestation.UndergroundWars;

public static class UwJobs
{
    public const string DeepPrefix = "UwDeep";
    public const string SurfacePrefix = "UwSurface";

    public static bool IsUwDepartment(string departmentId)
    {
        return TeamOf(departmentId) != UwTeam.None;
    }

    public static bool IsUwJob(string jobId)
    {
        return TeamOf(jobId) != UwTeam.None;
    }

    public static UwTeam TeamOf(string jobId)
    {
        if (jobId.StartsWith(DeepPrefix, StringComparison.Ordinal))
            return UwTeam.Deep;

        if (jobId.StartsWith(SurfacePrefix, StringComparison.Ordinal))
            return UwTeam.Surface;

        return UwTeam.None;
    }

    public static UwTeam Opposite(UwTeam team)
    {
        return team switch
        {
            UwTeam.Deep => UwTeam.Surface,
            UwTeam.Surface => UwTeam.Deep,
            _ => UwTeam.None,
        };
    }
}

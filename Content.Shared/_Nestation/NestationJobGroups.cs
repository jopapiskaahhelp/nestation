// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.Afghanistan;
using Content.Shared._Nestation.UndergroundWars;

namespace Content.Shared._Nestation;

public enum NestationJobGroup : byte
{
    Other,
    Afghanistan,
    UndergroundWars,
}

public static class NestationJobGroups
{
    public static NestationJobGroup OfJob(string jobId)
    {
        if (AfghanistanJobs.IsAfghanJob(jobId))
            return NestationJobGroup.Afghanistan;

        return UwJobs.IsUwJob(jobId) ? NestationJobGroup.UndergroundWars : NestationJobGroup.Other;
    }

    public static NestationJobGroup OfDepartment(string departmentId)
    {
        if (AfghanistanJobs.IsAfghanDepartment(departmentId))
            return NestationJobGroup.Afghanistan;

        return UwJobs.IsUwDepartment(departmentId) ? NestationJobGroup.UndergroundWars : NestationJobGroup.Other;
    }
}

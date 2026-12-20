// Nestation New City CC BY-NC 3.0
// The Afghanistan game mode content is adapted from Afgan14 (taken from Afgan14; original license applies).
namespace Content.Shared._Nestation.Afghanistan;

/// <summary>
/// Separates the Afghanistan game mode jobs (and their departments) from the jobs of the other modes.
/// A job or department belongs to Afghanistan if its prototype id starts with <see cref="Prefix"/>.
/// The character editor shows them on their own tab and each group can have its own "high" priority job.
/// </summary>
public static class AfghanistanJobs
{
    public const string Prefix = "Afghan";

    public static bool IsAfghanJob(string jobId) => jobId.StartsWith(Prefix, StringComparison.Ordinal);

    public static bool IsAfghanDepartment(string departmentId) => departmentId.StartsWith(Prefix, StringComparison.Ordinal);
}

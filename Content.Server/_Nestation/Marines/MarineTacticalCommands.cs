// Nestation New City CC BY-NC 3.0
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Nestation.Marines;

[AdminCommand(AdminFlags.Fun)]
public sealed class MarineTacticsCommand : IConsoleCommand
{
    public string Command => "marinetactics";
    public string Description => "Inspect live military AI squads, orders, intel, and hazards, or start the landing mission.";
    public string Help => "marinetactics [status | start [missionId]]";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var entMan = IoCManager.Resolve<IEntityManager>();

        if (args.Length > 0 && args[0] == "start")
        {
            var missionSys = entMan.System<MarineMissionSystem>();
            var started = missionSys.StartAllMissions(args.Length > 1 ? args[1] : null);
            shell.WriteLine($"Запущено миссий: {started}");
            return;
        }

        var director = entMan.System<MarineTacticalDirectorSystem>();
        shell.WriteLine(director.GetTacticalSummary());
    }
}

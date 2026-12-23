// Nestation New City CC BY-NC 3.0
using Content.Server.Administration;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Nestation.UndergroundWars;

[AdminCommand(AdminFlags.Debug)]
public sealed class UwGiveKpdCommand : LocalizedEntityCommands
{
    public override string Command => "uw_givekpd";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 1
            || !Enum.TryParse<UwTeam>(args[0], true, out var team)
            || team == UwTeam.None)
        {
            shell.WriteError(Loc.GetString("uw-cmd-givekpd-usage"));
            return;
        }

        var target = shell.Player?.AttachedEntity;
        if (args.Length > 1 && NetEntity.TryParse(args[1], out var net))
            target = EntityManager.GetEntity(net);

        if (target == null)
        {
            shell.WriteError(Loc.GetString("uw-cmd-givekpd-no-target"));
            return;
        }

        if (!EntityManager.System<UwTeamSystem>().GiveKpd(target.Value, team))
            shell.WriteError(Loc.GetString("uw-cmd-givekpd-failed"));
    }
}

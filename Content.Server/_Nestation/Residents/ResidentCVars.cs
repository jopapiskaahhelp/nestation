// Nestation New City CC BY-NC 3.0
using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.Server._Nestation.Residents;

[CVarDefs]
public sealed class ResidentCVars : CVars
{
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("residents.enabled", true, CVar.SERVERONLY);

    public static readonly CVarDef<int> MaxCount =
        CVarDef.Create("residents.max_count", 40, CVar.SERVERONLY);

    public static readonly CVarDef<bool> AutoActivities =
        CVarDef.Create("residents.auto_activities", true, CVar.SERVERONLY);

    public static readonly CVarDef<bool> Vending =
        CVarDef.Create("residents.vending", true, CVar.SERVERONLY);

    public static readonly CVarDef<bool> Vault =
        CVarDef.Create("residents.vault", true, CVar.SERVERONLY);
}

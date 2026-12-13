// Nestation New City CC BY-NC 3.0
namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    private static string RudeMemoryText(RudeKind kind, string name)
    {
        return kind switch
        {
            RudeKind.Mat => $"{name} ругался матом рядом со мной",
            RudeKind.Insult => $"{name} оскорблял меня",
            RudeKind.Parent => $"{name} оскорблял мою семью",
            RudeKind.Filth => $"{name} мерзко говорил про мою семью",
            RudeKind.Wish => $"{name} желал мне смерти",
            _ => $"{name} выкрикивал политические лозунги",
        };
    }

    private bool HasGrudge(ResidentComponent comp, EntityUid other, TimeSpan now)
    {
        for (var i = comp.Memories.Count - 1; i >= 0; i--)
        {
            var memory = comp.Memories[i];
            if (memory.Subject == other && memory.Weight >= 2.9f && now - memory.Last <= TimeSpan.FromMinutes(20))
                return true;
        }

        return false;
    }

    private void PruneKnowledge(ResidentComponent comp)
    {
        comp.KnownLoot.RemoveAll(loot => !Exists(loot.Entity));
    }
}

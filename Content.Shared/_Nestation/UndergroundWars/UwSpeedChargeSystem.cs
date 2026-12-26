// Nestation New City CC BY-NC 3.0
using Content.Shared._Nestation.BayonetCharge;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Shared._Nestation.UndergroundWars;

public sealed partial class UwSpeedChargeSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<UwSpeedChargeComponent, GetMeleeDamageEvent>(OnGetMeleeDamage, after: new[] { typeof(BayonetChargeSystem) });
    }

    private void OnGetMeleeDamage(Entity<UwSpeedChargeComponent> ent, ref GetMeleeDamageEvent args)
    {
        args.ResistanceBypass = false;
    }
}

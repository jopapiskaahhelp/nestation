// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.VendingMachines;
using Content.Shared.VendingMachines.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentSystem
{
    [Dependency] private SharedVendingMachineSystem _vending = default!;
    [Dependency] private SharedPowerReceiverSystem _receiver = default!;
    [Dependency] private AccessReaderSystem _accessReader = default!;

    private sealed class VendChoice
    {
        public EntityUid Machine;
        public string Item = string.Empty;
        public Vector2 Pos;
    }

    private bool MachineUsable(EntityUid uid, EntityUid machine, VendingMachineComponent vend)
    {
        if (vend.Broken || !_receiver.IsPowered(machine))
            return false;

        return !TryComp<AccessReaderComponent>(machine, out var reader) || _accessReader.IsAllowed(uid, machine, reader);
    }

    private string? PickVendItem(ResidentComponent comp, EntityUid machine, VendingMachineComponent vend, bool wantDrink, bool strict)
    {
        var options = new List<string>();
        foreach (var entry in _vending.GetAvailableInventory(machine, vend))
        {
            if (entry.Type != InventoryType.Regular || entry.Amount == 0)
                continue;

            var id = entry.ID.Id;
            if (!_proto.TryIndex<EntityPrototype>(id, out var proto)
                || !proto.TryGetComponent<EdibleComponent>(out var edible, EntityManager.ComponentFactory))
                continue;

            var drink = edible.Solution == "drink";
            if (strict && drink != wantDrink)
                continue;

            if (ResidentCatalog.IsAlcohol(id) && !comp.Traits.HasFlag(ResidentTrait.Drinker))
                continue;

            options.Add(id);
        }

        return options.Count == 0 ? null : _random.Pick(options);
    }

    private bool HasStock(EntityUid machine, VendingMachineComponent vend, string itemId)
    {
        foreach (var entry in _vending.GetAvailableInventory(machine, vend))
        {
            if (entry.Type == InventoryType.Regular && entry.ID.Id == itemId)
                return true;
        }

        return false;
    }

    private bool TryStartVending(EntityUid uid, ResidentComponent comp, TransformComponent xform, TimeSpan now, bool urgent, bool forSeat)
    {
        if (!_cfg.GetCVar(ResidentCVars.Vending) || comp.Vendor != null || now < comp.NextBuy)
            return false;

        if (comp.ZombieAware || comp.Mode != SurvivalMode.None)
            return false;

        comp.NextBuy = now + TimeSpan.FromSeconds(urgent ? 20f : _random.NextFloat(60f, 150f));

        var wantDrink = comp.ThirstRatio <= comp.HungerRatio;
        var pos = _transform.GetWorldPosition(xform);
        var list = new List<(VendChoice Choice, float Weight)>();

        var query = EntityQueryEnumerator<VendingMachineComponent, TransformComponent>();
        while (query.MoveNext(out var machine, out var vend, out var vendXform))
        {
            if (vendXform.MapID != xform.MapID || IsBad(comp, machine) || !MachineUsable(uid, machine, vend))
                continue;

            var machinePos = _transform.GetWorldPosition(vendXform);
            var dist = (machinePos - pos).Length();
            if (dist > (urgent ? 100f : 70f))
                continue;

            var item = PickVendItem(comp, machine, vend, wantDrink, urgent);
            if (item == null)
                continue;

            var weight = urgent ? 1f / (1f + dist / 20f) : JourneyWeight(dist);
            list.Add((new VendChoice { Machine = machine, Item = item, Pos = machinePos }, weight));
        }

        if (PickWeighted(list) is not { } choice || !TryResolveNear(xform.MapID, choice.Pos, out var coords))
            return false;

        ReleasePose(uid, comp);

        comp.Vendor = choice.Machine;
        comp.VendItem = choice.Item;
        comp.VendForSeat = forSeat;
        BeginActivityTravel(uid, comp, coords, 0.6f, now);
        return true;
    }

    private bool TryBuyAt(EntityUid uid, ResidentComponent comp, EntityUid machine, TimeSpan now)
    {
        if (!_cfg.GetCVar(ResidentCVars.Vending) || now < comp.NextBuy || HasRefreshment(uid)
            || !TryComp<VendingMachineComponent>(machine, out var vend) || !MachineUsable(uid, machine, vend))
            return false;

        var wantDrink = comp.ThirstRatio <= comp.HungerRatio;
        var strict = comp.HungerRatio < 0.5f || comp.ThirstRatio < 0.5f;
        var item = PickVendItem(comp, machine, vend, wantDrink, strict);
        if (item == null)
            return false;

        comp.Vendor = machine;
        comp.VendItem = item;
        comp.VendForSeat = true;
        ArriveAtVendor(uid, comp, machine, now);
        return comp.Vendor != null;
    }

    private void ArriveAtVendor(EntityUid uid, ResidentComponent comp, EntityUid machine, TimeSpan now)
    {
        StopMoving(uid);
        comp.Goal = null;
        comp.LastPos = null;

        var itemId = comp.VendItem;
        var close = Exists(machine) && (_transform.GetWorldPosition(machine) - _transform.GetWorldPosition(uid)).Length() < 2.8f;

        if (!close || !TryComp<VendingMachineComponent>(machine, out var vend) || !MachineUsable(uid, machine, vend) || !HasStock(machine, vend, itemId))
        {
            if (Exists(machine))
                MarkBad(comp, machine, 180f);

            comp.Vendor = null;
            comp.State = ResidentState.Idle;
            comp.PauseUntil = now + TimeSpan.FromSeconds(1);
            Say(uid, comp, "vend-empty");
            return;
        }

        FaceToward(uid, machine);
        _vending.AuthorizedVend(machine, uid, InventoryType.Regular, itemId, vend);

        comp.State = ResidentState.Dwell;
        comp.VendWait = now + TimeSpan.FromSeconds(2.6f);
        comp.DwellUntil = now + TimeSpan.FromSeconds(8);
        comp.NextWander = comp.DwellUntil;
        comp.NextBuy = now + TimeSpan.FromSeconds(_random.NextFloat(45f, 120f));

        var name = _proto.TryIndex<EntityPrototype>(itemId, out var proto) ? proto.Name : itemId;
        Say(uid, comp, "vend-buy", item: name, force: true);
    }

    private bool ThinkVending(EntityUid uid, ResidentComponent comp, TimeSpan now)
    {
        if (now < comp.VendWait)
            return true;

        var machine = comp.Vendor;
        var forSeat = comp.VendForSeat;
        comp.Vendor = null;

        var found = FindLoose(uid, comp, 3.5f, (category, _) => category is "food" or "drink" or "alcohol");
        if (found is not { } pick)
        {
            if (machine is { } failed)
                MarkBad(comp, failed, 120f);

            comp.State = ResidentState.Idle;
            return false;
        }

        if (forSeat || _random.Prob(0.7f))
            comp.SitIntent = now + TimeSpan.FromSeconds(90);

        StartTask(uid, comp, ResidentTaskKind.Pickup, pick.Item, "refreshment", 20f, now);
        return true;
    }
}

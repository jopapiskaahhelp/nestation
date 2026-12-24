// Nestation New City CC BY-NC 3.0
using System.Linq;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Storage;
using Robust.Shared.Containers;

namespace Content.Shared._Nestation.UndergroundWars;

public sealed partial class UwBoundSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<UwBoundComponent, BeingUnequippedAttemptEvent>(OnUnequip);
        SubscribeLocalEvent<UwBoundComponent, DropAttemptEvent>(OnDrop);
        SubscribeLocalEvent<UwBoundComponent, ContainerGettingInsertedAttemptEvent>(OnInsert);
    }

    private void OnUnequip(EntityUid uid, UwBoundComponent comp, BeingUnequippedAttemptEvent args)
    {
        if (args.User != args.UnEquipTarget)
        {
            args.Reason = "uw-bound-strip";
            args.Cancel();
            return;
        }

        if (HasComp<UwBackpackComponent>(uid) && HasBoundContents(uid))
        {
            args.Reason = "uw-bound-bag-pinned";
            args.Cancel();
        }
    }

    private void OnDrop(EntityUid uid, UwBoundComponent comp, DropAttemptEvent args)
    {
        args.Cancel();
    }

    private void OnInsert(EntityUid uid, UwBoundComponent comp, ContainerGettingInsertedAttemptEvent args)
    {
        if (comp.BoundTo is not { } owner)
            return;

        var holder = args.Container.Owner;
        if (holder == owner)
            return;

        if (TryComp<UwBoundComponent>(holder, out var bag)
            && bag.BoundTo == owner
            && HasComp<StorageComponent>(holder)
            && (!HasComp<UwBackpackComponent>(holder) || IsOnBack(holder, owner)))
        {
            return;
        }

        args.Cancel();
    }

    private bool IsOnBack(EntityUid bag, EntityUid owner)
    {
        return _inventory.TryGetContainingSlot(bag, out var slot)
               && slot.Name == "back"
               && _container.TryGetContainingContainer(bag, out var container)
               && container.Owner == owner;
    }

    public bool HasBoundContents(EntityUid bag)
    {
        if (!_container.TryGetContainer(bag, StorageComponent.ContainerId, out var container))
            return false;

        foreach (var item in container.ContainedEntities)
        {
            if (HasComp<UwBoundComponent>(item))
                return true;
        }

        return false;
    }

    public void Bind(EntityUid item, EntityUid owner)
    {
        var comp = EnsureComp<UwBoundComponent>(item);
        comp.BoundTo = owner;
        Dirty(item, comp);

        if (!_container.TryGetContainer(item, StorageComponent.ContainerId, out var container))
            return;

        foreach (var inner in container.ContainedEntities.ToArray())
        {
            Bind(inner, owner);
        }
    }

    public void BindAll(EntityUid mob)
    {
        var slots = _inventory.GetSlotEnumerator(mob);
        while (slots.MoveNext(out var slot))
        {
            if (slot.ContainedEntity is { } item)
                Bind(item, mob);
        }

        foreach (var held in _hands.EnumerateHeld(mob).ToArray())
        {
            Bind(held, mob);
        }
    }
}

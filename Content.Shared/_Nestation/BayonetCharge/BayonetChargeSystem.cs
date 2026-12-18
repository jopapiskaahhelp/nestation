using Content.Shared.Actions;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Execution;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Movement.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Components;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._Nestation.BayonetCharge;

public sealed partial class BayonetChargeSystem : EntitySystem
{
    [Dependency] private ActionContainerSystem _actionContainer = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private ItemSlotsSystem _itemSlots = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BayonetChargeComponent, GetItemActionsEvent>(OnGetActions);
        SubscribeLocalEvent<BayonetChargeComponent, BayonetChargeActionEvent>(OnChargeAction);
        SubscribeLocalEvent<BayonetChargeComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<BayonetChargeComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<BayonetChargeComponent, GetMeleeDamageEvent>(OnGetMeleeDamage);
        SubscribeLocalEvent<BayonetChargeComponent, MeleeHitEvent>(OnMeleeHit);
        SubscribeLocalEvent<BayonetChargingComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<BayonetChargingComponent>();
        while (query.MoveNext(out var uid, out var charging))
        {
            if (_timing.CurTime >= charging.EndTime ||
                !Exists(charging.Weapon) ||
                !_hands.IsHolding(uid, charging.Weapon))
            {
                EndCharge((uid, charging));
            }
        }
    }

    private bool TryGetBayonet(Entity<BayonetChargeComponent> gun, out EntityUid bayonet)
    {
        var item = _itemSlots.GetItemOrNull(gun.Owner, gun.Comp.SlotId);
        bayonet = item ?? default;
        return item != null;
    }

    private void OnGetActions(Entity<BayonetChargeComponent> gun, ref GetItemActionsEvent args)
    {
        if (!TryGetBayonet(gun, out _))
            return;

        args.AddAction(ref gun.Comp.ActionEntity, gun.Comp.Action);
    }

    private void OnInserted(Entity<BayonetChargeComponent> gun, ref EntInsertedIntoContainerMessage args)
    {
        if (!_net.IsServer || args.Container.ID != gun.Comp.SlotId)
            return;

        AttachMelee(gun, args.Entity);

        if (!TryGetHolder(gun, out var holder))
            return;

        if (!_actionContainer.EnsureAction(gun, ref gun.Comp.ActionEntity, gun.Comp.Action))
            return;

        Dirty(gun);
        _actions.GrantActions(holder, new[] { gun.Comp.ActionEntity.Value }, gun.Owner);
    }

    private void OnRemoved(Entity<BayonetChargeComponent> gun, ref EntRemovedFromContainerMessage args)
    {
        if (!_net.IsServer || args.Container.ID != gun.Comp.SlotId)
            return;

        DetachMelee(gun);

        if (!TryGetHolder(gun, out var holder))
            return;

        if (TryComp<BayonetChargingComponent>(holder, out var charging) && charging.Weapon == gun.Owner)
            EndCharge((holder, charging));

        _actions.RemoveProvidedActions(holder, gun.Owner);
    }

    private bool TryGetHolder(EntityUid gun, out EntityUid holder)
    {
        holder = default;

        if (!_container.TryGetContainingContainer((gun, null, null), out var container))
            return false;

        if (!HasComp<HandsComponent>(container.Owner) || !_hands.IsHolding(container.Owner, gun))
            return false;

        holder = container.Owner;
        return true;
    }

    private void AttachMelee(Entity<BayonetChargeComponent> gun, EntityUid bayonet)
    {
        if (HasComp<MeleeWeaponComponent>(gun) || !TryComp<MeleeWeaponComponent>(bayonet, out var knifeMelee))
            return;

        AddComp(gun, new MeleeWeaponComponent
        {
            Damage = new(knifeMelee.Damage),
            AttackRate = knifeMelee.AttackRate,
            HitSound = knifeMelee.HitSound,
            Animation = knifeMelee.Animation,
        });

        EnsureComp<AltFireMeleeComponent>(gun);

        gun.Comp.AddedMelee = true;
        Dirty(gun);
    }

    private void DetachMelee(Entity<BayonetChargeComponent> gun)
    {
        if (!gun.Comp.AddedMelee)
            return;

        gun.Comp.AddedMelee = false;
        Dirty(gun);

        RemComp<AltFireMeleeComponent>(gun);
        RemComp<MeleeWeaponComponent>(gun);
    }

    private void OnChargeAction(Entity<BayonetChargeComponent> gun, ref BayonetChargeActionEvent args)
    {
        if (args.Handled)
            return;

        var user = args.Performer;

        if (HasComp<BayonetChargingComponent>(user) ||
            !_hands.IsHolding(user, gun.Owner) ||
            !TryGetBayonet(gun, out _))
        {
            return;
        }

        var charging = EnsureComp<BayonetChargingComponent>(user);
        charging.Weapon = gun.Owner;
        charging.SpeedMultiplier = gun.Comp.SpeedMultiplier;
        charging.EndTime = _timing.CurTime + gun.Comp.Duration;
        Dirty(user, charging);

        _movement.RefreshMovementSpeedModifiers(user);
        _audio.PlayPredicted(gun.Comp.ChargeSound, user, user, AudioParams.Default.WithVariation(0.05f));

        if (_net.IsServer)
            _audio.PlayGlobal(gun.Comp.RingSound, user, AudioParams.Default.WithVolume(gun.Comp.RingVolume));

        args.Handled = true;
    }

    private void OnRefreshSpeed(Entity<BayonetChargingComponent> user, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(user.Comp.SpeedMultiplier);
    }

    private bool IsChargingWith(EntityUid user, EntityUid weapon, out BayonetChargingComponent charging)
    {
        if (TryComp<BayonetChargingComponent>(user, out var found) && found.Weapon == weapon)
        {
            charging = found;
            return true;
        }

        charging = default!;
        return false;
    }

    private void OnGetMeleeDamage(Entity<BayonetChargeComponent> gun, ref GetMeleeDamageEvent args)
    {
        if (IsChargingWith(args.User, gun.Owner, out _))
            args.ResistanceBypass = true;
    }

    private void OnMeleeHit(Entity<BayonetChargeComponent> gun, ref MeleeHitEvent args)
    {
        if (!args.IsHit || args.HitEntities.Count == 0)
            return;

        if (!IsChargingWith(args.User, gun.Owner, out var charging))
            return;

        foreach (var target in args.HitEntities)
        {
            if (!HasComp<HumanoidProfileComponent>(target))
                continue;

            args.BonusDamage += args.BaseDamage * (GetCritMultiplier(gun) - 1f);
            break;
        }

        EndCharge((args.User, charging));
    }

    private float GetCritMultiplier(Entity<BayonetChargeComponent> gun)
    {
        if (TryGetBayonet(gun, out var bayonet) && TryComp<ExecutionComponent>(bayonet, out var execution))
            return execution.DamageMultiplier;

        return gun.Comp.DefaultCritMultiplier;
    }

    private void EndCharge(Entity<BayonetChargingComponent> user)
    {
        var weapon = user.Comp.Weapon;

        RemComp<BayonetChargingComponent>(user.Owner);
        _movement.RefreshMovementSpeedModifiers(user.Owner);

        if (TryComp<BayonetChargeComponent>(weapon, out var gun) && gun.ActionEntity != null)
            _actions.SetCooldown(gun.ActionEntity.Value, gun.Cooldown);
    }
}

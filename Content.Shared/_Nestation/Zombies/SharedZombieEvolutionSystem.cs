// Nestation New City CC BY-NC 3.0
using Content.Shared.ActionBlocker;
using Content.Shared.Interaction.Events;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;

namespace Content.Shared._Nestation.Zombies;

public abstract partial class SharedZombieEvolutionSystem : EntitySystem
{
    [Dependency] protected ActionBlockerSystem Blocker = default!;
    [Dependency] protected MovementSpeedModifierSystem Movement = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ZombieStageComponent, RefreshMovementSpeedModifiersEvent>(OnStageSpeed);
        SubscribeLocalEvent<ZombieStageComponent, AfterAutoHandleStateEvent>(OnStageState);

        SubscribeLocalEvent<ZombieMutantComponent, RefreshMovementSpeedModifiersEvent>(OnMutantSpeed);
        SubscribeLocalEvent<ZombieMutantComponent, AfterAutoHandleStateEvent>(OnMutantState);
        SubscribeLocalEvent<ZombieMutantComponent, UpdateCanMoveEvent>(OnMutantCanMove);
        SubscribeLocalEvent<ZombieMutantComponent, AttackAttemptEvent>(OnMutantAttack);
    }

    private void OnStageSpeed(Entity<ZombieStageComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var modifier = ent.Comp.Stage switch
        {
            ZombieStage.Frenzy => ent.Comp.FrenzySpeed,
            ZombieStage.Decay => ent.Comp.DecaySpeed,
            _ => 1f,
        };

        args.ModifySpeed(modifier, modifier);
    }

    private void OnStageState(Entity<ZombieStageComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        Movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnMutantSpeed(Entity<ZombieMutantComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var modifier = ent.Comp.Mutating ? 0f : ent.Comp.SpeedModifier;
        args.ModifySpeed(modifier, modifier);
    }

    private void OnMutantState(Entity<ZombieMutantComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        Blocker.UpdateCanMove(ent);
        Movement.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnMutantCanMove(Entity<ZombieMutantComponent> ent, ref UpdateCanMoveEvent args)
    {
        if (ent.Comp.Mutating && ent.Comp.LifeStage <= ComponentLifeStage.Running)
            args.Cancel();
    }

    private void OnMutantAttack(Entity<ZombieMutantComponent> ent, ref AttackAttemptEvent args)
    {
        if (ent.Comp.Mutating)
            args.Cancel();
    }
}

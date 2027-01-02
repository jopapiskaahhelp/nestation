// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Nestation.Zombies;
using Content.Server.Zombies;
using Content.Shared._Nestation.Pain;
using Content.Shared._Nestation.Zombies;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Temperature.Components;
using Content.Shared.Zombies;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Zombie;

[TestOf(typeof(ZombieEvolutionSystem))]
public sealed class ZombieEvolutionTests : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task Timeline()
    {
        var npc = SEntMan.GetEntity(await Spawn("MobHuman"));
        var baseSpeed = 0f;

        await Server.WaitAssertion(() =>
        {
            // The test map is a freezing vacuum, keep the cold from skewing the speeds.
            SEntMan.RemoveComponent<TemperatureSpeedComponent>(SPlayer);
            SEntMan.RemoveComponent<TemperatureSpeedComponent>(npc);

            var zombie = SEntMan.System<ZombieSystem>();
            zombie.ZombifyEntity(SPlayer);
            zombie.ZombifyEntity(npc);
        });
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<PainComponent>(SPlayer), Is.False);
            Assert.That(SEntMan.HasComponent<PainComponent>(npc), Is.False);

            // Frenzy is a 35% bonus on top of the usual zombie speed.
            baseSpeed = Speed(SPlayer) / 1.35f;
        });

        await RunSeconds((float) ZombieEvolutionSystem.FrenzyDuration.TotalSeconds + 2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Speed(SPlayer), Is.EqualTo(baseSpeed).Within(0.01f));

            // The first mutation takes the NPC and leaves the player alone.
            Assert.That(SEntMan.HasComponent<ZombieMutantComponent>(npc));
            Assert.That(SEntMan.HasComponent<ZombieMutantComponent>(SPlayer), Is.False);
        });

        await RunSeconds((float) ZombieEvolutionSystem.MutationDuration.TotalSeconds + 2);

        await Server.WaitAssertion(() =>
        {
            var mutant = SEntMan.GetComponent<ZombieMutantComponent>(npc);
            var thresholds = SEntMan.System<MobThresholdSystem>();

            Assert.That(mutant.Mutating, Is.False);
            Assert.That(SEntMan.GetComponent<MobStateComponent>(npc).CurrentState, Is.EqualTo(MobState.Alive));
            Assert.That(thresholds.GetThresholdForState(npc, MobState.Critical).Float(), Is.EqualTo(mutant.CriticalThreshold));
            Assert.That(thresholds.GetThresholdForState(npc, MobState.Dead).Float(), Is.EqualTo(mutant.DeadThreshold));
        });

        var client = ToClient(npc);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<SpriteComponent>(client).Scale.X, Is.EqualTo(2f).Within(0.01f));
        });

        await RunSeconds((float) ZombieEvolutionSystem.DecayAfter.TotalSeconds);

        await Server.WaitAssertion(() =>
        {
            // The mutant never decays and stays awake.
            Assert.That(SEntMan.HasComponent<ZombieStageComponent>(npc), Is.False);
            Assert.That(Speed(npc), Is.GreaterThan(baseSpeed));

            // With no NPC zombies left, the next mutation takes the player.
            Assert.That(SEntMan.HasComponent<ZombieMutantComponent>(SPlayer));
        });
    }

    [Test]
    public async Task Decay()
    {
        var baseSpeed = 0f;

        await Server.WaitAssertion(() =>
        {
            SEntMan.RemoveComponent<TemperatureSpeedComponent>(SPlayer);
            SEntMan.System<ZombieSystem>().ZombifyEntity(SPlayer);
            baseSpeed = Speed(SPlayer) / 1.35f;

            var stage = SEntMan.GetComponent<ZombieStageComponent>(SPlayer);
            stage.TurnedAt -= ZombieEvolutionSystem.DecayAfter;
        });
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Speed(SPlayer), Is.EqualTo(baseSpeed * 0.8f).Within(0.01f));
            Assert.That(SEntMan.HasComponent<ZombieComponent>(SPlayer));
        });
    }

    [Test]
    public async Task PlayerTakingMutantCanDash()
    {
        var npc = SEntMan.GetEntity(await Spawn("MobHuman"));

        // The jump is refused while weightless, and the mutant needs floor to fly over.
        await AddGravity();
        for (var x = -1; x <= 5; x++)
        {
            await SetTile(Plating, SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.Grid, x, 0)), MapData.Grid);
        }

        await Server.WaitAssertion(() =>
        {
            SEntMan.System<ZombieSystem>().ZombifyEntity(npc);
            SEntMan.System<ZombieEvolutionSystem>().StartMutation(npc);
        });
        await RunSeconds((float) ZombieEvolutionSystem.MutationDuration.TotalSeconds + 2);

        var start = Vector2.Zero;
        await Server.WaitAssertion(() =>
        {
            Server.PlayerMan.SetAttachedEntity(ServerSession, npc);
            var transform = SEntMan.System<SharedTransformSystem>();
            transform.SetLocalRotation(npc, Direction.East.ToAngle());
            start = transform.GetWorldPosition(npc);
        });
        await RunTicks(15);

        await Client.WaitAssertion(() =>
        {
            var actions = CEntMan.System<Content.Client.Actions.ActionsSystem>();
            var dash = actions.GetClientActions()
                .Single(action => CEntMan.GetComponent<MetaDataComponent>(action).EntityPrototype?.ID == "ActionZombieMutantDash");
            actions.TriggerAction(dash);
        });
        await RunSeconds(2);

        await Server.WaitAssertion(() =>
        {
            var moved = SEntMan.System<SharedTransformSystem>().GetWorldPosition(npc) - start;
            Assert.That(moved.X, Is.EqualTo(3f).Within(0.75f));
        });
    }

    private float Speed(EntityUid uid)
    {
        return SEntMan.GetComponent<MovementSpeedModifierComponent>(uid).CurrentSprintSpeed;
    }
}

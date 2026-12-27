// Nestation New City CC BY-NC 3.0
using System.Linq;
using System.Numerics;
using Content.Server.Weapons.Melee;
using Content.Shared._Nestation.BayonetCharge;
using Content.Shared._Nestation.Pain;
using Content.Shared._Nestation.UndergroundWars;
using Content.Shared.Body.Systems;
using Content.Shared.Chasm;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Physics;
using Content.Shared.Roles;
using Content.Shared.SSDIndicator;
using Content.Shared.Station.Systems;
using Content.Shared.Tag;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Nestation.UndergroundWars;

public sealed partial class UwEliteSystem : EntitySystem
{
    private const float Reach = 1.35f;
    private const float Aggro = 40f;
    private const float Nearby = 5f;
    private const float HomeRadius = 2.5f;
    private const float ChargeRange = 20f;
    private const int PlanBudget = 4000;
    private const int BlockMask = (int) CollisionGroup.MobMask;

    private static readonly EntProtoId Guard = "UwEliteGuard";
    private static readonly ProtoId<StartingGearPrototype> DeepGear = "UwEliteDeepGear";
    private static readonly ProtoId<StartingGearPrototype> SurfaceGear = "UwEliteSurfaceGear";
    private static readonly ProtoId<TagPrototype> Wooden = "Wooden";
    private static readonly TimeSpan ThinkInterval = TimeSpan.FromSeconds(0.1);
    private static readonly TimeSpan BayonetInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan IgnoreTime = TimeSpan.FromSeconds(8);
    private static readonly Vector2i[] Steps = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private MeleeWeaponSystem _melee = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedDoorSystem _door = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private BloodstreamSystem _blood = default!;
    [Dependency] private StationSpawningSystem _spawning = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private UwBoundSystem _bound = default!;
    [Dependency] private UwTeamSystem _team = default!;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
        SubscribeLocalEvent<UwPointsLockedEvent>(OnLocked);
    }

    private void OnLocked(ref UwPointsLockedEvent ev)
    {
        var defender = UwJobs.Opposite(ev.Attacker);
        var kind = defender == UwTeam.Deep ? UwSpawnKind.DeepStart : UwSpawnKind.SurfaceStart;
        var spawns = new List<EntityCoordinates>();

        var query = EntityQueryEnumerator<UwSpawnMarkerComponent, TransformComponent>();
        while (query.MoveNext(out _, out var marker, out var xform))
        {
            if (marker.Kind == kind)
                spawns.Add(xform.Coordinates);
        }

        if (spawns.Count == 0)
            return;

        SpawnGuard(defender, ev.Attacker, _random.Pick(spawns));
    }

    public void RemoveGuards()
    {
        var query = EntityQueryEnumerator<UwEliteComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            QueueDel(uid);
        }
    }

    public void SpawnGuard(UwTeam defender, UwTeam enemy, EntityCoordinates coordinates)
    {
        var uid = Spawn(Guard, coordinates);

        RemComp<PainComponent>(uid);
        RemComp<SlowOnDamageComponent>(uid);
        RemComp<SSDIndicatorComponent>(uid);
        RemComp<SatiationComponent>(uid);
        RemComp<SatiationDamageComponent>(uid);
        RemComp<SatiationSpeedModifierComponent>(uid);
        RemComp<SatiationCounterAlertComponent>(uid);

        _spawning.EquipStartingGear(uid, defender == UwTeam.Deep ? DeepGear : SurfaceGear, false);
        _bound.BindAll(uid);

        foreach (var held in _hands.EnumerateHeld(uid).ToArray())
        {
            EnsureComp<UnremoveableComponent>(held);
        }

        if (TryComp<CombatModeComponent>(uid, out var combat))
            _combat.SetInCombatMode(uid, true, combat);

        var comp = EnsureComp<UwEliteComponent>(uid);
        comp.Enemy = enemy;
        comp.NextBayonet = _timing.CurTime + BayonetInterval;

        var spawned = Transform(uid);
        if (spawned.GridUid is { } gridUid && TryComp<MapGridComponent>(gridUid, out var grid))
            comp.Home = _maps.WorldToTile(gridUid, grid, _transform.GetWorldPosition(spawned));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<UwEliteComponent, TransformComponent, InputMoverComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform, out var mover))
        {
            if (!_mobState.IsAlive(uid))
            {
                comp.MoveDir = Vector2.Zero;
            }
            else if (now >= comp.NextThink)
            {
                comp.NextThink = now + ThinkInterval;
                Think(uid, comp, xform, now);
            }

            ApplyMovement(uid, comp, mover);
        }
    }

    private void ApplyMovement(EntityUid uid, UwEliteComponent comp, InputMoverComponent mover)
    {
        var input = comp.MoveDir;
        if (input != Vector2.Zero)
            input = (-_mover.GetParentGridAngle(mover)).RotateVec(input);

        mover.CurTickWalkMovement = Vector2.Zero;
        mover.CurTickSprintMovement = input;
        mover.LastInputTick = _timing.CurTick;
        mover.LastInputSubTick = ushort.MaxValue;

        var moving = comp.MoveDir != Vector2.Zero;
        if (moving == comp.WasMoving)
            return;

        comp.WasMoving = moving;
        var ev = new SpriteMoveEvent(moving);
        RaiseLocalEvent(uid, ref ev);
    }

    private void Think(EntityUid uid, UwEliteComponent comp, TransformComponent xform, TimeSpan now)
    {
        _blood.TryModifyBleedAmount(uid, -100f);

        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        var pos = _transform.GetWorldPosition(xform);
        var charging = HasComp<BayonetChargingComponent>(uid);

        CheckStuck(comp, pos, now);

        if (comp.Target is { } old && !IsEnemy(uid, comp, old, now))
        {
            if (Exists(old) && !_mobState.IsAlive(old))
                comp.Returning = true;

            comp.Target = null;
            comp.Path.Clear();
        }

        if (!charging
            && now >= comp.NextBayonet
            && Nearest(uid, comp, pos, ChargeRange, now) is { } prey
            && TryCharge(uid))
        {
            comp.NextBayonet = now + BayonetInterval;
            comp.Target = prey;
            comp.Returning = false;
            comp.RetreatUntil = TimeSpan.Zero;
            comp.Path.Clear();
            charging = true;
        }

        var homeDistance = (TileCenter(gridUid, grid, comp.Home) - pos).Length();
        if (comp.Returning && homeDistance <= HomeRadius)
            comp.Returning = false;

        if (!charging)
        {
            var range = comp.Returning ? Nearby : Aggro;
            if (comp.Target is { } current && Distance(current, pos) > range)
                comp.Target = null;

            if (Nearest(uid, comp, pos, range, now) is { } near
                && (comp.Target is not { } kept || Distance(near, pos) + 3f < Distance(kept, pos)))
            {
                comp.Target = near;
            }
        }

        if (comp.Target is not { } target)
        {
            if (homeDistance <= HomeRadius || !Travel(uid, comp, gridUid, grid, pos, comp.Home, now))
                comp.MoveDir = Vector2.Zero;

            return;
        }

        var targetPos = _transform.GetWorldPosition(target);
        var to = targetPos - pos;
        var distance = to.Length();
        var dir = distance > 0.01f ? to / distance : Vector2.UnitY;

        if (now >= comp.NextStrafe)
        {
            comp.Strafe = _random.Prob(0.5f) ? 1f : -1f;
            comp.NextStrafe = now + TimeSpan.FromSeconds(_random.NextFloat(0.3f, 0.8f));
        }

        var side = new Vector2(-dir.Y, dir.X) * comp.Strafe;

        if (distance <= Reach && Strike(uid, target) && !charging)
            comp.RetreatUntil = now + TimeSpan.FromSeconds(0.5);

        if (!charging && now < comp.RetreatUntil)
        {
            Move(comp, gridUid, grid, pos, side * 1.1f - dir, side);
        }
        else if (!Clear(gridUid, grid, pos, targetPos))
        {
            var goal = _maps.WorldToTile(gridUid, grid, targetPos);
            if (!Travel(uid, comp, gridUid, grid, pos, goal, now))
                LoseInterest(comp, now);
        }
        else if (charging)
        {
            Move(comp, gridUid, grid, pos, dir, dir);
        }
        else if (distance > 1.1f)
        {
            Move(comp, gridUid, grid, pos, dir + side * 0.75f, dir);
        }
        else
        {
            Move(comp, gridUid, grid, pos, side, -dir);
        }
    }

    private void CheckStuck(UwEliteComponent comp, Vector2 pos, TimeSpan now)
    {
        if (now < comp.NextStuck)
            return;

        comp.NextStuck = now + TimeSpan.FromSeconds(1.5);

        if (comp.MoveDir != Vector2.Zero && (pos - comp.LastPos).Length() < 0.25f)
        {
            comp.Path.Clear();
            comp.StuckCount++;
            if (comp.StuckCount >= 3)
                LoseInterest(comp, now);
        }
        else
        {
            comp.StuckCount = 0;
        }

        comp.LastPos = pos;
    }

    private void LoseInterest(UwEliteComponent comp, TimeSpan now)
    {
        if (comp.Target is { } target)
            comp.Ignored[target] = now + IgnoreTime;

        comp.Target = null;
        comp.Returning = true;
        comp.StuckCount = 0;
        comp.MoveDir = Vector2.Zero;
        comp.Path.Clear();
    }

    private bool IsEnemy(EntityUid uid, UwEliteComponent comp, EntityUid target, TimeSpan now)
    {
        return !TerminatingOrDeleted(target)
               && HasComp<UwMapUserComponent>(target)
               && _team.GetTeam(target) == comp.Enemy
               && _mobState.IsAlive(target)
               && Transform(target).GridUid == Transform(uid).GridUid
               && (!comp.Ignored.TryGetValue(target, out var until) || now >= until);
    }

    private EntityUid? Nearest(EntityUid uid, UwEliteComponent comp, Vector2 pos, float range, TimeSpan now)
    {
        EntityUid? best = null;
        var bestDistance = range;

        var query = EntityQueryEnumerator<UwMapUserComponent>();
        while (query.MoveNext(out var target, out _))
        {
            if (!IsEnemy(uid, comp, target, now))
                continue;

            var distance = Distance(target, pos);
            if (distance > bestDistance)
                continue;

            best = target;
            bestDistance = distance;
        }

        return best;
    }

    private float Distance(EntityUid target, Vector2 pos)
    {
        return (_transform.GetWorldPosition(target) - pos).Length();
    }

    private bool Strike(EntityUid uid, EntityUid target)
    {
        return _melee.TryGetWeapon(uid, out var weaponUid, out var weapon)
               && _melee.AttemptLightAttack(uid, weaponUid, weapon, target);
    }

    private bool TryCharge(EntityUid uid)
    {
        foreach (var held in _hands.EnumerateHeld(uid).ToArray())
        {
            if (!HasComp<BayonetChargeComponent>(held))
                continue;

            var ev = new BayonetChargeActionEvent { Performer = uid };
            RaiseLocalEvent(held, ev);
            return ev.Handled;
        }

        return false;
    }

    private void Move(UwEliteComponent comp, EntityUid gridUid, MapGridComponent grid, Vector2 pos, Vector2 wanted, Vector2 fallback)
    {
        if (Safe(gridUid, grid, pos, wanted))
            comp.MoveDir = Vector2.Normalize(wanted);
        else if (Safe(gridUid, grid, pos, fallback))
            comp.MoveDir = Vector2.Normalize(fallback);
        else
            comp.MoveDir = Vector2.Zero;
    }

    private bool Safe(EntityUid gridUid, MapGridComponent grid, Vector2 pos, Vector2 dir)
    {
        if (dir.LengthSquared() < 0.001f)
            return false;

        var step = Vector2.Normalize(dir);
        return Open(gridUid, grid, _maps.WorldToTile(gridUid, grid, pos + step * 0.65f));
    }

    private bool Clear(EntityUid gridUid, MapGridComponent grid, Vector2 from, Vector2 to)
    {
        var delta = to - from;
        var length = delta.Length();
        if (length < 0.4f)
            return true;

        var side = new Vector2(-delta.Y, delta.X) / length * 0.3f;
        var samples = (int) MathF.Ceiling(length / 0.35f);

        for (var i = 1; i <= samples; i++)
        {
            var point = from + delta * (i / (float) samples);
            if (!Open(gridUid, grid, _maps.WorldToTile(gridUid, grid, point + side))
                || !Open(gridUid, grid, _maps.WorldToTile(gridUid, grid, point - side)))
            {
                return false;
            }
        }

        return true;
    }

    private bool Travel(EntityUid uid, UwEliteComponent comp, EntityUid gridUid, MapGridComponent grid, Vector2 pos, Vector2i goal, TimeSpan now)
    {
        var start = _maps.WorldToTile(gridUid, grid, pos);
        if (start == goal)
        {
            var rest = TileCenter(gridUid, grid, goal) - pos;
            comp.MoveDir = rest.Length() > 0.2f ? Vector2.Normalize(rest) : Vector2.Zero;
            return true;
        }

        if (now >= comp.NextRepath || comp.Path.Count == 0 && comp.PathGoal != goal)
        {
            comp.NextRepath = now + TimeSpan.FromSeconds(0.5);
            comp.PathGoal = goal;
            if (!Plan(comp, gridUid, grid, start, goal))
                return false;
        }

        while (comp.Path.Count > 0 && (TileCenter(gridUid, grid, comp.Path[0]) - pos).Length() < 0.35f)
        {
            comp.Path.RemoveAt(0);
        }

        if (comp.Path.Count == 0)
        {
            comp.NextRepath = now;
            comp.MoveDir = Vector2.Zero;
            return true;
        }

        var next = comp.Path[0];
        var nextPos = TileCenter(gridUid, grid, next);

        foreach (var anchored in _maps.GetAnchoredEntities(gridUid, grid, next).ToArray())
        {
            if (!IsBlocking(anchored))
                continue;

            if (IsWooden(anchored))
            {
                if ((nextPos - pos).Length() > Reach)
                    continue;

                comp.MoveDir = Vector2.Zero;
                comp.StuckCount = 0;
                Strike(uid, anchored);
                return true;
            }

            if (TryComp<DoorComponent>(anchored, out var door))
                _door.TryOpen(anchored, door, uid);
        }

        var here = TileCenter(gridUid, grid, start);
        var lane = nextPos - here;
        if (lane.LengthSquared() > 0.01f)
        {
            var along = Math.Clamp(Vector2.Dot(pos - here, lane) / lane.LengthSquared(), 0f, 1f);
            var closest = here + lane * along;
            if ((pos - closest).Length() > 0.2f)
                nextPos = closest;
        }

        var move = nextPos - pos;
        comp.MoveDir = move.LengthSquared() > 0.001f ? Vector2.Normalize(move) : Vector2.Zero;
        return true;
    }

    private bool Plan(UwEliteComponent comp, EntityUid gridUid, MapGridComponent grid, Vector2i start, Vector2i goal)
    {
        comp.Path.Clear();

        var best = new Dictionary<Vector2i, float> { [start] = 0f };
        var parent = new Dictionary<Vector2i, Vector2i>();
        var closed = new HashSet<Vector2i>();
        var open = new PriorityQueue<Vector2i, float>();
        open.Enqueue(start, 0f);

        var budget = PlanBudget;
        while (budget-- > 0 && open.TryDequeue(out var current, out _))
        {
            if (current == goal)
            {
                for (var cursor = goal; cursor != start; cursor = parent[cursor])
                {
                    comp.Path.Add(cursor);
                }

                comp.Path.Reverse();
                return true;
            }

            if (!closed.Add(current))
                continue;

            foreach (var step in Steps)
            {
                var next = current + step;
                if (closed.Contains(next))
                    continue;

                var cost = next == goal ? 1f : TileCost(gridUid, grid, next);
                if (cost < 0f)
                    continue;

                var total = best[current] + cost;
                if (best.TryGetValue(next, out var known) && known <= total)
                    continue;

                best[next] = total;
                parent[next] = current;
                open.Enqueue(next, total + Math.Abs(goal.X - next.X) + Math.Abs(goal.Y - next.Y));
            }
        }

        return false;
    }

    private float TileCost(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        if (!_maps.TryGetTileRef(gridUid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty)
            return -1f;

        var cost = 1f;
        foreach (var anchored in _maps.GetAnchoredEntities(gridUid, grid, tile))
        {
            if (IsHazard(anchored))
                return -1f;

            if (!IsBlocking(anchored))
                continue;

            if (IsWooden(anchored))
                cost = MathF.Max(cost, 6f);
            else if (HasComp<DoorComponent>(anchored))
                cost = MathF.Max(cost, 2f);
            else
                return -1f;
        }

        return cost;
    }

    private bool Open(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        if (!_maps.TryGetTileRef(gridUid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty)
            return false;

        foreach (var anchored in _maps.GetAnchoredEntities(gridUid, grid, tile))
        {
            if (IsHazard(anchored) || IsBlocking(anchored))
                return false;
        }

        return true;
    }

    private bool IsHazard(EntityUid uid)
    {
        if (HasComp<ChasmComponent>(uid))
            return true;

        var id = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
        return id.StartsWith("FloorLava") || id.StartsWith("FloorLiquidPlasma");
    }

    private bool IsBlocking(EntityUid uid)
    {
        if (TryComp<PhysicsComponent>(uid, out var physics) && !physics.CanCollide)
            return false;

        if (!TryComp<FixturesComponent>(uid, out var fixtures))
            return false;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (fixture.Hard && (fixture.CollisionLayer & BlockMask) != 0)
                return true;
        }

        return false;
    }

    private bool IsWooden(EntityUid uid)
    {
        var id = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
        if (id.StartsWith("Curtain"))
            return false;

        return _tags.HasTag(uid, Wooden)
               || id.Contains("Wood")
               || TryComp<DamageableComponent>(uid, out var damageable)
               && damageable.DamageModifierSetId?.Id is "Wood" or "WoodMod";
    }

    private Vector2 TileCenter(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        return _transform.ToMapCoordinates(_maps.GridTileToLocal(gridUid, grid, tile)).Position;
    }
}

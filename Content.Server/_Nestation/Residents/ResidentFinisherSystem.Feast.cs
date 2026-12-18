// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Server.NPC.Components;
using Content.Shared._Nestation.Residents;
using Content.Shared.Body;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Physics;
using Content.Shared.Zombies;
using Robust.Shared.Audio;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public sealed partial class ResidentFinisherSystem
{
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private BodySystem _body = default!;
    [Dependency] private DetachableOrganSystem _detachable = default!;
    [Dependency] private SharedVisualBodySystem _visualBody = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private ISharedPlayerManager _players = default!;

    private const float FeastWindow = 3f;
    private const float FeastRange = 5f;
    private const float FeastSoundRange = 6f;
    private const float FeastDownAt = 0.35f;

    private static readonly EntProtoId SkeletonBody = "MobSkeletonPerson";

    private static readonly SoundSpecifier[] ChewSounds =
    {
        new SoundPathSpecifier("/Audio/Items/eating_1.ogg"),
        new SoundPathSpecifier("/Audio/Items/eating_2.ogg"),
        new SoundPathSpecifier("/Audio/Items/eating_3.ogg"),
        new SoundPathSpecifier("/Audio/Effects/bite.ogg"),
        new SoundPathSpecifier("/Audio/Effects/gib1.ogg"),
        new SoundPathSpecifier("/Audio/Effects/gib2.ogg"),
        new SoundPathSpecifier("/Audio/Effects/gib3.ogg"),
    };

    private static readonly SoundSpecifier TearSound = new SoundCollectionSpecifier("gib");

    private static readonly Vector2[] FeastAxes =
    {
        new(0f, -1f),
        new(1f, 0f),
        new(-1f, 0f),
        new(0f, 1f),
    };

    private static readonly int[][] FeastPerms =
    {
        new[] { 0, 1, 2 },
        new[] { 0, 2, 1 },
        new[] { 1, 0, 2 },
        new[] { 1, 2, 0 },
        new[] { 2, 0, 1 },
        new[] { 2, 1, 0 },
    };

    private static readonly HashSet<string> KeepSlots = new()
    {
        "back",
        "belt",
        "id",
        "pocket1",
        "pocket2",
        "suitstorage",
    };

    private static readonly ProtoId<OrganCategoryPrototype> HeadCategory = "Head";

    private static readonly HashSet<ProtoId<OrganCategoryPrototype>> LimbCategories = new()
    {
        "ArmLeft",
        "ArmRight",
        "LegLeft",
        "LegRight",
    };

    private sealed class FeastScript
    {
        public EntityUid Victim;
        public EntityUid[] Zombies = new EntityUid[ResidentFeastTimings.Size];
        public Vector2[] Starts = new Vector2[ResidentFeastTimings.Size];
        public Vector2[] Slots = new Vector2[ResidentFeastTimings.Size];
        public Vector2 VictimPos;
        public TimeSpan Start;
        public TimeSpan NextSound;
        public TimeSpan NextSpill;
        public bool Downed;
        public bool Gored;
    }

    private readonly List<FeastScript> _feasts = new();

    private void RecordHit(EntityUid zombie, EntityUid victim)
    {
        if (zombie == victim || !HasComp<HumanoidProfileComponent>(victim) || HasComp<ZombieComponent>(victim))
            return;

        if (!_hits.TryGetValue(victim, out var map))
        {
            map = new Dictionary<EntityUid, TimeSpan>();
            _hits[victim] = map;
        }

        map[zombie] = _timing.CurTime;
    }

    private void PruneHits(TimeSpan now)
    {
        var window = TimeSpan.FromSeconds(FeastWindow);
        var dead = new List<EntityUid>();

        foreach (var (victim, map) in _hits)
        {
            if (!Exists(victim))
            {
                dead.Add(victim);
                continue;
            }

            var stale = new List<EntityUid>();
            foreach (var (zombie, at) in map)
            {
                if (now - at > window)
                    stale.Add(zombie);
            }

            foreach (var zombie in stale)
                map.Remove(zombie);

            if (map.Count == 0)
                dead.Add(victim);
        }

        foreach (var victim in dead)
            _hits.Remove(victim);
    }

    private bool SlotFree(MapId map, Vector2 pos)
    {
        if (!_maps.TryFindGridAt(map, pos, out var gridUid, out var grid))
            return false;

        var tile = _maps.WorldToTile(gridUid, grid, pos);
        return !_maps.GetTileRef(gridUid, grid, tile).Tile.IsEmpty
               && !_turf.IsTileBlocked(gridUid, tile, CollisionGroup.Impassable, grid);
    }

    private bool TryPickSlots(MapId map, Vector2 victimPos, out Vector2[] slots, out Vector2[] dirs)
    {
        slots = new Vector2[ResidentFeastTimings.Size];
        dirs = new Vector2[ResidentFeastTimings.Size];

        foreach (var axis in FeastAxes)
        {
            var side = new Vector2(-axis.Y, axis.X);
            slots[0] = victimPos + axis * ResidentFeastTimings.MiddleDist;
            slots[1] = victimPos + side * ResidentFeastTimings.SideDist;
            slots[2] = victimPos - side * ResidentFeastTimings.SideDist;

            if (!SlotFree(map, slots[0]) || !SlotFree(map, slots[1]) || !SlotFree(map, slots[2]))
                continue;

            dirs[0] = -axis;
            dirs[1] = -side;
            dirs[2] = side;
            return true;
        }

        return false;
    }

    private bool TryBeginFeast(EntityUid victim, FixedPoint2 projected)
    {
        if (!_hits.TryGetValue(victim, out var hitters) || hitters.Count < ResidentFeastTimings.Size)
            return false;

        var now = _timing.CurTime;

        if (Busy(victim) || (_cooldown.TryGetValue(victim, out var victimUntil) && victimUntil > now))
            return false;

        if (!HasComp<HumanoidProfileComponent>(victim) || HasComp<ZombieComponent>(victim) || HasComp<ZombieImmuneComponent>(victim)
            || !_mobState.IsAlive(victim) || _container.IsEntityInContainer(victim))
            return false;

        if (!_thresholds.TryGetThresholdForState(victim, MobState.Critical, out var crit) || projected < crit.Value)
            return false;

        var victimXform = Transform(victim);
        if (victimXform.MapID == MapId.Nullspace)
            return false;

        var victimPos = _transform.GetWorldPosition(victimXform);
        var window = TimeSpan.FromSeconds(FeastWindow);
        var pool = new List<(EntityUid Uid, Vector2 Pos, float Dist)>();

        foreach (var (zombie, at) in hitters)
        {
            if (now - at > window || zombie == victim || !Exists(zombie))
                continue;

            if (Busy(zombie) || !_mobState.IsAlive(zombie) || _container.IsEntityInContainer(zombie))
                continue;

            if (_cooldown.TryGetValue(zombie, out var zombieUntil) && zombieUntil > now)
                continue;

            var xform = Transform(zombie);
            if (xform.MapID != victimXform.MapID)
                continue;

            var pos = _transform.GetWorldPosition(xform);
            var dist = (pos - victimPos).Length();
            if (dist > FeastRange || !_examine.InRangeUnOccluded(zombie, victim, FeastRange + 0.5f))
                continue;

            pool.Add((zombie, pos, dist));
        }

        if (pool.Count < ResidentFeastTimings.Size)
            return false;

        pool.Sort((x, y) => x.Dist.CompareTo(y.Dist));

        if (!TryPickSlots(victimXform.MapID, victimPos, out var slots, out var dirs))
            return false;

        var best = FeastPerms[0];
        var bestCost = float.MaxValue;
        foreach (var perm in FeastPerms)
        {
            var cost = 0f;
            for (var i = 0; i < ResidentFeastTimings.Size; i++)
                cost += (pool[perm[i]].Pos - slots[i]).Length();

            if (cost < bestCost)
            {
                bestCost = cost;
                best = perm;
            }
        }

        var feast = new FeastScript
        {
            Victim = victim,
            VictimPos = victimPos,
            Start = now,
            NextSound = now + TimeSpan.FromSeconds(ResidentFeastTimings.Approach),
            NextSpill = now + TimeSpan.FromSeconds(ResidentFeastTimings.Approach),
            Slots = slots,
        };

        var until = now + TimeSpan.FromSeconds(ResidentFeastTimings.Total + 1.2f);
        var netZombies = new NetEntity[ResidentFeastTimings.Size];

        for (var i = 0; i < ResidentFeastTimings.Size; i++)
        {
            var zombie = pool[best[i]].Uid;
            feast.Zombies[i] = zombie;
            feast.Starts[i] = pool[best[i]].Pos;
            netZombies[i] = GetNetEntity(zombie);
            _pending.Add(zombie);
        }

        _pending.Add(victim);
        _hits.Remove(victim);

        var feastDirs = dirs;

        _deferred.Add(() =>
        {
            _pending.Remove(victim);
            foreach (var zombie in feast.Zombies)
                _pending.Remove(zombie);

            if (!Exists(victim) || !_mobState.IsAlive(victim))
                return;

            foreach (var zombie in feast.Zombies)
            {
                if (!Exists(zombie) || !_mobState.IsAlive(zombie))
                    return;
            }

            CommitFeast(feast, netZombies, feastDirs, until);
        });

        return true;
    }

    private void CommitFeast(FeastScript feast, NetEntity[] netZombies, Vector2[] dirs, TimeSpan until)
    {
        var victim = feast.Victim;

        for (var i = 0; i < ResidentFeastTimings.Size; i++)
        {
            var zombie = feast.Zombies[i];

            AddComp(zombie, new ResidentFinisherComponent { Partner = victim, Until = until, Invulnerable = false });
            RemComp<NPCMeleeCombatComponent>(zombie);
            _steering.Unregister(zombie);
            _transform.SetWorldRotation(zombie, dirs[i].ToWorldAngle());
        }

        AddComp(victim, new ResidentFinisherComponent { Partner = feast.Zombies[0], Until = until });
        _steering.Unregister(victim);
        _stun.TryAddStunDuration(victim, TimeSpan.FromSeconds(ResidentFeastTimings.Total + 0.5f));
        _chat.TryEmoteWithChat(victim, "Scream", ignoreActionBlocker: true);

        RaiseNetworkEvent(new ResidentFeastEvent(GetNetEntity(victim), netZombies, dirs), Filter.Pvs(victim, entityManager: EntityManager));

        _feasts.Add(feast);
    }

    private void UpdateFeast(TimeSpan now)
    {
        for (var i = _feasts.Count - 1; i >= 0; i--)
        {
            var feast = _feasts[i];
            var finished = true;

            try
            {
                finished = StepFeast(feast, now);
            }
            catch (Exception e)
            {
                Log.Error($"Resident feast failed: {e}");
            }

            if (!finished)
                continue;

            EndFeast(feast, now);
            _feasts.RemoveAt(i);
        }
    }

    private bool StepFeast(FeastScript f, TimeSpan now)
    {
        if (!Exists(f.Victim) || !HasComp<ResidentFinisherComponent>(f.Victim))
            return true;

        var elapsed = (float) (now - f.Start).TotalSeconds;
        var map = Transform(f.Victim).MapID;
        var alive = 0;

        for (var i = 0; i < ResidentFeastTimings.Size; i++)
        {
            var zombie = f.Zombies[i];
            if (zombie == EntityUid.Invalid)
                continue;

            if (!Exists(zombie) || !HasComp<ResidentFinisherComponent>(zombie) || !_mobState.IsAlive(zombie) || Transform(zombie).MapID != map)
            {
                ReleaseZombie(zombie, f.Victim, now);
                f.Zombies[i] = EntityUid.Invalid;
                continue;
            }

            var pos = elapsed < ResidentFeastTimings.Approach
                ? Vector2.Lerp(f.Starts[i], f.Slots[i], Ease(elapsed / ResidentFeastTimings.Approach))
                : f.Slots[i];

            Place(zombie, pos);
            alive++;
        }

        if (alive == 0)
            return true;

        Place(f.Victim, f.VictimPos);

        if (!f.Downed && elapsed >= FeastDownAt)
        {
            f.Downed = true;
            _standing.Down(f.Victim, true, true, true);
            _audio.PlayPvs(ThudSound, f.Victim);
            _audio.PlayPvs(SplatSound, f.Victim);
            for (var i = 0; i < 4; i++)
                Spill(f.Victim, 1.1f, _random.NextFloat(4f, 8f));
        }

        if (elapsed >= ResidentFeastTimings.Approach && elapsed <= ResidentFeastTimings.FeedEnd)
        {
            if (now >= f.NextSound)
            {
                f.NextSound = now + TimeSpan.FromSeconds(_random.NextFloat(0.5f, 0.85f));
                PlayMono(_transform.GetMapCoordinates(f.Victim), _random.Pick(ChewSounds), -2f);
            }

            if (now >= f.NextSpill)
            {
                f.NextSpill = now + TimeSpan.FromSeconds(0.9f);
                Spill(f.Victim, 1.0f, _random.NextFloat(2f, 5f));
            }
        }

        if (!f.Gored && elapsed >= ResidentFeastTimings.GoreAt)
        {
            f.Gored = true;
            Gore(f.Victim);
        }

        return elapsed >= ResidentFeastTimings.Total;
    }

    private void EndFeast(FeastScript f, TimeSpan now)
    {
        EntityUid? origin = null;

        for (var i = 0; i < ResidentFeastTimings.Size; i++)
        {
            var zombie = f.Zombies[i];
            if (zombie == EntityUid.Invalid)
                continue;

            origin ??= zombie;
            ReleaseZombie(zombie, f.Victim, now);
        }

        if (!Exists(f.Victim))
            return;

        RemComp<ResidentFinisherComponent>(f.Victim);
        _cooldown[f.Victim] = now + TimeSpan.FromSeconds(VictimCooldown);

        if (!f.Gored)
            ForceCrit(f.Victim, origin);
    }

    private void ReleaseZombie(EntityUid zombie, EntityUid victim, TimeSpan now)
    {
        if (!Exists(zombie))
            return;

        RemComp<ResidentFinisherComponent>(zombie);
        _cooldown[zombie] = now + TimeSpan.FromSeconds(ZombieCooldown);

        if (TryComp<ResidentComponent>(zombie, out var resident))
        {
            resident.PreyIgnore[victim] = now + TimeSpan.FromSeconds(90);
            resident.RoamTarget = null;
        }

        if (TryComp<ResidentZombieComponent>(zombie, out var state))
        {
            if (state.Prey == victim)
                state.Prey = null;

            state.LastKnown = null;
            state.Noise = null;
        }
    }

    private void PlayMono(MapCoordinates origin, SoundSpecifier sound, float volume)
    {
        var filter = Filter.Empty().AddInRange(origin, FeastSoundRange, _players, EntityManager);

        foreach (var session in filter.Recipients)
        {
            if (session.AttachedEntity is not { } listener)
                continue;

            var distance = (_transform.GetMapCoordinates(listener).Position - origin.Position).Length();
            if (distance > FeastSoundRange)
                continue;

            var gain = volume - 10f * (distance / FeastSoundRange);
            var audioParams = AudioParams.Default.WithVolume(gain).WithPitchScale(_random.NextFloat(0.9f, 1.05f));
            _audio.PlayGlobal(sound, Filter.SinglePlayer(session), false, audioParams);
        }
    }

    private void Gore(EntityUid victim)
    {
        _mobState.ChangeMobState(victim, MobState.Dead);

        var held = new List<EntityUid>(_hands.EnumerateHeld(victim));
        foreach (var item in held)
            _hands.TryDrop(victim, item, checkActionBlocker: false, doDropInteraction: false);

        StripClothes(victim);
        BoneBody(victim);
        TearLimbs(victim);

        for (var i = 0; i < 6; i++)
            Spill(victim, 1.3f, _random.NextFloat(4f, 9f));
    }

    private void StripClothes(EntityUid victim)
    {
        if (!_inventory.TryGetSlots(victim, out var slots))
            return;

        foreach (var slot in slots)
        {
            if (!_inventory.TryGetSlotEntity(victim, slot.Name, out _))
                continue;

            if (!_inventory.TryUnequip(victim, slot.Name, out var removed, silent: true, force: true))
                continue;

            if (!KeepSlots.Contains(slot.Name))
                QueueDel(removed.Value);
        }
    }

    private void BoneBody(EntityUid victim)
    {
        var skeleton = Spawn(SkeletonBody, Transform(victim).Coordinates);
        _visualBody.CopyAppearanceFrom(skeleton, victim);
        QueueDel(skeleton);

        if (!_visualBody.TryGatherMarkingsData(victim, null, out var profiles, out _, out _))
            return;

        var result = new Dictionary<ProtoId<OrganCategoryPrototype>, OrganProfileData>();
        foreach (var (category, profile) in profiles)
        {
            var data = profile;
            data.SkinColor = BloodyBone(_random.NextFloat(0f, 1f));
            result[category] = data;
        }

        _visualBody.ApplyProfiles(victim, result);
    }

    private static Color BloodyBone(float roll)
    {
        var pale = new Color(0.86f, 0.47f, 0.42f);
        var dark = new Color(0.62f, 0.2f, 0.18f);
        return Color.InterpolateBetween(pale, dark, roll);
    }

    private void TearLimbs(EntityUid victim)
    {
        var origin = _transform.GetWorldPosition(victim);
        var head = new List<EntityUid>();
        var limbs = new List<EntityUid>();

        foreach (var organ in _body.EnumerateOrgans<DetachableOrganComponent>(victim))
        {
            if (organ.Comp1.Category is not { } category)
                continue;

            if (category == HeadCategory)
                head.Add(organ.Owner);
            else if (LimbCategories.Contains(category))
                limbs.Add(organ.Owner);
        }

        _random.Shuffle(limbs);

        var pieces = new List<EntityUid>(head);
        var count = Math.Min(limbs.Count, _random.Prob(0.5f) ? 2 : 3);
        for (var i = 0; i < count; i++)
            pieces.Add(limbs[i]);

        foreach (var organ in pieces)
        {
            if (_detachable.Detach(organ) is not { } piece)
                continue;

            var pos = origin + _random.NextAngle().ToVec() * _random.NextFloat(0.35f, 1.1f);
            _transform.SetWorldPosition(piece, pos);
            _audio.PlayPvs(TearSound, piece);
            Spill(piece, 0.5f, _random.NextFloat(3f, 6f));
        }
    }
}

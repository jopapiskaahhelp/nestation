using System.Numerics;
using Content.Shared._Nestation.PitBike;
using Content.Shared.Body;
using Content.Shared.Buckle.Components;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._Nestation.PitBike;

public sealed partial class PitBikeRiderAnimationSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private BodySystem _body = default!;
    [Dependency] private MarkingManager _marking = default!;

    private const float MountTime = 0.55f;
    private const float DismountTime = 0.45f;
    private const float ShiftTime = 0.25f;
    private const float MountHop = 0.20f;
    private const float DismountHop = 0.16f;
    private const float MaxSpeed = 9f;

    private const float ArmLength = 0.31f;
    private const float ArmMin = 0.9f;
    private const float ArmMax = 1.4f;
    private const float GripFwd = 0.30f;

    private const float SpreadFront = 0.42f;
    private const float SpreadSide = 0.12f;
    private const float LegGainFront = 0.30f;
    private const float LegGainSide = 0.55f;
    private const float LegSwing = 0.9f;

    private const float BodyFwd = 0.04f;
    private const float BodyFwdSpeed = 0.05f;
    private const float BodyDrop = 0.02f;
    private const float HeadFwd = 0.07f;
    private const float HeadFwdSpeed = 0.04f;
    private const float HeadDrop = 0.03f;
    private const float HeadTilt = 0.30f;
    private const float Crouch = 0.05f;

    private const float DriftLean = 0.22f;
    private const float BikeSkid = 0.30f;

    private static readonly Vector2 Up = new(0f, 1f);
    private static readonly Vector2 Rest = new(0f, -1f);
    private static readonly Vector2 NeckPx = new(16f, 12f);

    private static readonly Vector2[] FwdByFacing =
    {
        new(0f, -1f),
        new(0f, 1f),
        new(1f, 0f),
        new(-1f, 0f),
    };

    private enum Mode : byte { Mount, Ride, Dismount, Shift }

    private enum Group : byte { Head, Arms, Hands, Legs, Feet }

    private readonly record struct Spec(object Key, Group Group, int Limb);

    private static readonly Spec[] Specs = BuildSpecs();

    private readonly record struct Role(
        float BodyFwd, float BodyUp, float Crouch,
        float LegGainFront, float LegGainSide, float SpreadFront, float SpreadSide,
        float GripFwd, float GripUp, float GripLateral,
        float HeadFwd, float HeadDrop, float HeadTilt);

    private static readonly Role[] Roles =
    {
        new(0.04f, 0f, 0.05f, 0.30f, 0.55f, 0.42f, 0.12f, 0.30f, 0f, 0.75f, 0.05f, 0.03f, 0.30f),
        new(0.02f, 0f, 0.04f, 0.28f, 0.50f, 0.40f, 0.12f, 0.20f, -0.02f, 0.55f, 0.04f, 0.02f, 0.22f),
        new(0.02f, 0.09f, 0f, 0.10f, 0.22f, 0.30f, 0.08f, 0.20f, -0.07f, 0.60f, 0.025f, 0f, 0.12f),
        new(0.05f, 0.05f, 0.03f, 0.35f, 0.45f, 0.38f, 0.10f, 0.20f, -0.05f, 0.55f, 0.06f, 0.04f, 0.28f),
    };

    private static readonly Vector2[,] Shoulders =
    {
        { new(22f, 11f), new(9f, 11f) },
        { new(9f, 11f), new(22f, 11f) },
        { new(13.5f, 12f), new(13.5f, 12f) },
        { new(18.5f, 12f), new(18.5f, 12f) },
    };

    private static readonly Vector2[,] Hips =
    {
        { new(18f, 23f), new(13f, 23f) },
        { new(13f, 23f), new(18f, 23f) },
        { new(16f, 23f), new(15.5f, 23f) },
        { new(16.5f, 23f), new(16f, 23f) },
    };

    private static readonly bool[,] ArmCcw =
    {
        { true, false },
        { false, true },
        { true, true },
        { false, false },
    };

    private sealed class Rider
    {
        public EntityUid Uid;
        public EntityUid Bike;
        public Mode Mode;
        public TimeSpan Start;
        public Vector2 StartDelta;
        public float Lean;
        public Vector2 LastPos;
        public Vector2 LastLocal;
        public bool HasLocal;
        public (Vector2 Offset, Vector2 Scale, Angle Rotation)? Base;
        public Dictionary<object, (Vector2 Offset, Angle Rotation, Vector2 Scale)> LayerBase = new();
        public List<Spec> Extra = new();
        public TimeSpan NextExtra;
    }

    private readonly Dictionary<EntityUid, Rider> _riders = new();
    private readonly Dictionary<EntityUid, Vector2> _prev = new();
    private readonly Dictionary<EntityUid, (Angle Base, float Tilt)> _bikeTilt = new();
    private readonly List<Rider> _active = new();
    private float _prune;

    private static Spec[] BuildSpecs()
    {
        var list = new List<Spec>();

        void E(HumanoidVisualLayers k, Group g, int limb = 0) => list.Add(new Spec(k, g, limb));
        void S(string k, Group g) => list.Add(new Spec(k, g, 0));

        E(HumanoidVisualLayers.Head, Group.Head);
        E(HumanoidVisualLayers.Hair, Group.Head);
        E(HumanoidVisualLayers.FacialHair, Group.Head);
        E(HumanoidVisualLayers.Eyes, Group.Head);
        E(HumanoidVisualLayers.Snout, Group.Head);
        E(HumanoidVisualLayers.SnoutCover, Group.Head);
        E(HumanoidVisualLayers.HeadSide, Group.Head);
        E(HumanoidVisualLayers.HeadTop, Group.Head);

        E(HumanoidVisualLayers.LArm, Group.Arms, 0);
        E(HumanoidVisualLayers.RArm, Group.Arms, 1);
        E(HumanoidVisualLayers.LHand, Group.Hands, 0);
        E(HumanoidVisualLayers.RHand, Group.Hands, 1);
        E(HumanoidVisualLayers.LLeg, Group.Legs, 0);
        E(HumanoidVisualLayers.RLeg, Group.Legs, 1);
        E(HumanoidVisualLayers.LFoot, Group.Feet, 0);
        E(HumanoidVisualLayers.RFoot, Group.Feet, 1);

        for (var i = 0; i < 3; i++)
        {
            S($"head-{i}", Group.Head);
            S($"mask-{i}", Group.Head);
            S($"eyes-{i}", Group.Head);
            S($"ears-{i}", Group.Head);
        }

        return list.ToArray();
    }

    private static Vector2 Norm(Vector2 v)
    {
        var l = v.Length();
        return l > 0.0001f ? v / l : Rest;
    }

    private static float Wrap(float a)
    {
        while (a > MathF.PI)
            a -= MathF.PI * 2f;

        while (a <= -MathF.PI)
            a += MathF.PI * 2f;

        return a;
    }

    private static float Smooth(float p)
    {
        p = Math.Clamp(p, 0f, 1f);
        return p * p * (3f - 2f * p);
    }

    private static float PhiFromAim(Vector2 aim)
    {
        return Wrap(MathF.Atan2(aim.Y, aim.X) + MathF.PI / 2f);
    }

    private static float Branch(Vector2 aim, bool ccw)
    {
        var p = PhiFromAim(aim);

        if (ccw)
            return p >= -0.4f ? p : p + MathF.PI * 2f;

        return p <= 0.4f ? p : p - MathF.PI * 2f;
    }

    private static Vector2 Rotate(Vector2 v, float a)
    {
        var c = MathF.Cos(a);
        var s = MathF.Sin(a);
        return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    private static Vector2 PxToRel(Vector2 px)
    {
        return new Vector2((px.X - 16f) / 32f, (16f - px.Y) / 32f);
    }

    private static Vector2 PivotOffset(Vector2 pivotPx, float phi, float scale)
    {
        var s = PxToRel(pivotPx);
        var r = Rotate(s, phi);
        return s - r * scale;
    }

    private static Vector2 Limit(Vector2 v, float max)
    {
        var l = v.Length();
        return l > max ? v / l * max : v;
    }

    private Vector2 ToLocal(SpriteComponent sprite, Angle worldRot, Vector2 world)
    {
        var rot = sprite.NoRotation ? -_eye.CurrentEye.Rotation : worldRot;
        return (-rot).RotateVec(world);
    }

    private Vector2 ToWorld(SpriteComponent sprite, Angle worldRot, Vector2 local)
    {
        var rot = sprite.NoRotation ? -_eye.CurrentEye.Rotation : worldRot;
        return rot.RotateVec(local);
    }

    private int FacingOf(Angle rot)
    {
        var angle = (rot + _eye.CurrentEye.Rotation).Reduced().FlipPositive();
        return SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, angle) switch
        {
            RsiDirection.South => 0,
            RsiDirection.North => 1,
            RsiDirection.East => 2,
            _ => 3,
        };
    }

    private Vector2 FwdWorld(int facing)
    {
        return (-_eye.CurrentEye.Rotation).RotateVec(FwdByFacing[facing]);
    }

    private bool TryIndex(EntityUid uid, SpriteComponent sprite, object key, out int index)
    {
        return TryLayerIndex((uid, sprite), key, out index);
    }

    private bool TryLayerIndex(Entity<SpriteComponent?> ent, object key, out int index)
    {
        if (key is Enum enumKey)
            return _sprite.LayerMapTryGet(ent, enumKey, out index, false);

        if (key is string stringKey)
            return _sprite.LayerMapTryGet(ent, stringKey, out index, false);

        index = -1;
        return false;
    }

    private static bool TryGroupOf(HumanoidVisualLayers part, out Group group, out int limb)
    {
        limb = 0;

        switch (part)
        {
            case HumanoidVisualLayers.Hair:
            case HumanoidVisualLayers.FacialHair:
            case HumanoidVisualLayers.Head:
            case HumanoidVisualLayers.Snout:
            case HumanoidVisualLayers.SnoutCover:
            case HumanoidVisualLayers.HeadSide:
            case HumanoidVisualLayers.HeadTop:
            case HumanoidVisualLayers.Eyes:
            case HumanoidVisualLayers.Special:
                group = Group.Head;
                return true;

            case HumanoidVisualLayers.LArm:
                group = Group.Arms;
                return true;

            case HumanoidVisualLayers.RArm:
                group = Group.Arms;
                limb = 1;
                return true;

            case HumanoidVisualLayers.LHand:
                group = Group.Hands;
                return true;

            case HumanoidVisualLayers.RHand:
                group = Group.Hands;
                limb = 1;
                return true;

            case HumanoidVisualLayers.LLeg:
                group = Group.Legs;
                return true;

            case HumanoidVisualLayers.RLeg:
                group = Group.Legs;
                limb = 1;
                return true;

            case HumanoidVisualLayers.LFoot:
                group = Group.Feet;
                return true;

            case HumanoidVisualLayers.RFoot:
                group = Group.Feet;
                limb = 1;
                return true;
        }

        group = default;
        return false;
    }

    private void RefreshExtra(Rider rider, TimeSpan now)
    {
        if (now < rider.NextExtra)
            return;

        rider.NextExtra = now + TimeSpan.FromSeconds(0.5);
        rider.Extra.Clear();

        foreach (var organ in _body.EnumerateOrgans<VisualOrganMarkingsComponent>(rider.Uid))
        {
            foreach (var markings in organ.Comp2.Markings.Values)
            {
                foreach (var marking in markings)
                {
                    if (!_marking.TryGetMarking(marking, out var proto) || !TryGroupOf(proto.BodyPart, out var group, out var limb))
                        continue;

                    foreach (var layer in proto.Sprites)
                    {
                        if (layer is SpriteSpecifier.Rsi rsi)
                            rider.Extra.Add(new Spec($"{proto.ID}-{rsi.RsiState}", group, limb));
                    }
                }
            }
        }
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _timing.CurTime;

        ScanBuckles(now);
        UpdateRiders(now, frameTime);
        UpdateBikes(frameTime);

        _prune += frameTime;
        if (_prune > 5f)
        {
            _prune = 0f;
            PrunePrev();
        }
    }

    private void ScanBuckles(TimeSpan now)
    {
        var query = EntityQueryEnumerator<BuckleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var buckle, out var xform))
        {
            var pos = _transform.GetWorldPosition(xform);

            if (buckle.BuckledTo is { } strap && HasComp<PitBikeComponent>(strap))
            {
                if (!_riders.TryGetValue(uid, out var rider))
                {
                    BeginMount(uid, strap, pos, now);
                }
                else if (rider.Mode == Mode.Dismount)
                {
                    Restore(rider);
                    _riders.Remove(uid);
                    BeginMount(uid, strap, pos, now);
                }
                else
                {
                    rider.Bike = strap;
                }

                continue;
            }

            _prev[uid] = pos;

            if (_riders.TryGetValue(uid, out var leaving) && leaving.Mode != Mode.Dismount)
                BeginDismount(leaving, pos, now);
        }
    }

    private void PrunePrev()
    {
        List<EntityUid>? dead = null;

        foreach (var uid in _prev.Keys)
        {
            if (!TerminatingOrDeleted(uid))
                continue;

            dead ??= new List<EntityUid>();
            dead.Add(uid);
        }

        if (dead == null)
            return;

        foreach (var uid in dead)
            _prev.Remove(uid);
    }

    private void BeginMount(EntityUid uid, EntityUid strap, Vector2 pos, TimeSpan now)
    {
        var delta = _prev.TryGetValue(uid, out var before) ? before - pos : Vector2.Zero;

        if (delta.LengthSquared() < 0.0004f)
        {
            var facing = FacingOf(_transform.GetWorldRotation(strap));
            var fwd = FwdWorld(facing);
            delta = new Vector2(-fwd.Y, fwd.X) * 0.5f;
        }

        _riders[uid] = new Rider
        {
            Uid = uid,
            Bike = strap,
            Mode = Mode.Mount,
            Start = now,
            StartDelta = Limit(delta, 1.2f),
            LastPos = pos,
        };
    }

    private void BeginDismount(Rider rider, Vector2 pos, TimeSpan now)
    {
        rider.Mode = Mode.Dismount;
        rider.Start = now;
        rider.StartDelta = Limit(rider.LastPos - pos, 1.2f);
    }

    private void UpdateRiders(TimeSpan now, float frameTime)
    {
        if (_riders.Count == 0)
            return;

        _active.Clear();
        _active.AddRange(_riders.Values);

        foreach (var rider in _active)
        {
            if (TerminatingOrDeleted(rider.Uid) || !TryComp(rider.Uid, out SpriteComponent? sprite))
            {
                _riders.Remove(rider.Uid);
                continue;
            }

            var e = (float) (now - rider.Start).TotalSeconds;

            if (rider.Mode == Mode.Mount && e >= MountTime)
                rider.Mode = Mode.Ride;

            if (rider.Mode == Mode.Shift && e >= ShiftTime)
                rider.Mode = Mode.Ride;

            if (rider.Mode == Mode.Dismount && e >= DismountTime)
            {
                Restore(rider, sprite);
                _riders.Remove(rider.Uid);
                continue;
            }

            if (rider.Mode != Mode.Dismount)
            {
                var local = Transform(rider.Uid).LocalPosition;

                if (rider.Mode == Mode.Ride && rider.HasLocal && Exists(rider.Bike)
                    && (local - rider.LastLocal).LengthSquared() > 0.0025f)
                {
                    var bikeRot = _transform.GetWorldRotation(rider.Bike);
                    rider.StartDelta = Limit(bikeRot.RotateVec(rider.LastLocal - local), 1.2f);
                    rider.Mode = Mode.Shift;
                    rider.Start = now;
                    e = 0f;
                }

                rider.LastLocal = local;
                rider.HasLocal = true;
                rider.LastPos = _transform.GetWorldPosition(rider.Uid);
            }

            Apply(rider, sprite, e, now, frameTime);
        }
    }

    private void Restore(Rider rider, SpriteComponent? sprite = null)
    {
        if (sprite == null && !TryComp(rider.Uid, out sprite))
            return;

        var ent = (rider.Uid, sprite);

        if (rider.Base is { } b)
        {
            _sprite.SetOffset(ent, b.Offset);
            _sprite.SetScale(ent, b.Scale);
            _sprite.SetRotation(ent, b.Rotation);
        }

        foreach (var (key, lb) in rider.LayerBase)
        {
            if (!TryLayerIndex(ent, key, out var index)
                || !_sprite.TryGetLayer(ent, index, out _, false))
            {
                continue;
            }

            _sprite.LayerSetOffset(ent, index, lb.Offset);
            _sprite.LayerSetRotation(ent, index, lb.Rotation);
            _sprite.LayerSetScale(ent, index, lb.Scale);
        }
    }

    private void Apply(Rider rider, SpriteComponent sprite, float e, TimeSpan now, float frameTime)
    {
        rider.Base ??= (sprite.Offset, sprite.Scale, sprite.Rotation);
        var b = rider.Base.Value;
        var ent = (rider.Uid, sprite);

        var rot = _transform.GetWorldRotation(rider.Uid);
        var facing = FacingOf(rot);
        var fwd = FwdWorld(facing);
        var side = new Vector2(-fwd.Y, fwd.X);

        var seatIndex = TryComp(rider.Uid, out PitBikeRiderComponent? seatComp) ? seatComp.Seat : 0;
        var role = Roles[Math.Clamp(seatIndex, 0, Roles.Length - 1)];

        var speed = 0f;
        if (Exists(rider.Bike) && TryComp(rider.Bike, out PhysicsComponent? physics))
            speed = Math.Clamp(physics.LinearVelocity.Length() / MaxSpeed, 0f, 1f);

        var driftSign = 0;
        if (rider.Mode != Mode.Dismount && Exists(rider.Bike) && TryComp(rider.Bike, out PitBikeDriftingComponent? drift))
            driftSign = drift.Sign;

        float w;
        var delta = Vector2.Zero;
        var hop = 0f;
        var swing = 0f;
        var squash = 0f;

        switch (rider.Mode)
        {
            case Mode.Mount:
            {
                var p = Math.Clamp(e / MountTime, 0f, 1f);
                w = Smooth(MathF.Min(1f, p / 0.7f));
                delta = rider.StartDelta * (1f - Smooth(p));
                hop = MountHop * MathF.Sin(MathF.PI * p);
                swing = MathF.Sin(MathF.PI * Math.Clamp(p / 0.75f, 0f, 1f));
                squash = p > 0.6f ? 0.07f * MathF.Sin(MathF.PI * (p - 0.6f) / 0.4f) : 0f;
                break;
            }

            case Mode.Dismount:
            {
                var p = Math.Clamp(e / DismountTime, 0f, 1f);
                w = 1f - Smooth(MathF.Min(1f, p / 0.6f));
                delta = rider.StartDelta * (1f - Smooth(p));
                hop = DismountHop * MathF.Sin(MathF.PI * p);
                swing = MathF.Sin(MathF.PI * Math.Clamp(p / 0.7f, 0f, 1f));
                squash = p > 0.7f ? 0.08f * MathF.Sin(MathF.PI * (p - 0.7f) / 0.3f) : 0f;
                break;
            }

            case Mode.Shift:
            {
                var p = Math.Clamp(e / ShiftTime, 0f, 1f);
                w = 1f;
                delta = rider.StartDelta * (1f - Smooth(p));
                hop = 0.05f * MathF.Sin(MathF.PI * p);
                break;
            }

            default:
                w = 1f;
                break;
        }

        var t = (float) now.TotalSeconds;
        var vibration = (Up * MathF.Sin(t * 53f) * 0.006f + side * MathF.Sin(t * 41f) * 0.004f) * (speed * w);

        var body = delta + Up * hop + (fwd * (role.BodyFwd + BodyFwdSpeed * speed) + Rest * BodyDrop + Up * role.BodyUp) * w + vibration;
        var zScale = MathF.Max(0.7f, 1f - role.Crouch * w * (0.5f + 0.5f * speed) - squash);

        var leanTarget = driftSign * DriftLean * w;
        rider.Lean += (leanTarget - rider.Lean) * MathF.Min(1f, frameTime * 9f);

        _sprite.SetOffset(ent, b.Offset + ToLocal(sprite, rot, body));
        _sprite.SetScale(ent, b.Scale * zScale);
        _sprite.SetRotation(ent, b.Rotation + new Angle(rider.Lean));

        var headWorld = (fwd * (role.HeadFwd + HeadFwdSpeed * speed) + Rest * role.HeadDrop) * w;
        var tiltK = role.HeadTilt * w * (0.4f + 0.6f * speed);
        var tilt = facing == 2 ? -tiltK : facing == 3 ? tiltK : 0f;
        var headOffset = PivotOffset(NeckPx, tilt, 1f) + ToLocal(sprite, rot, headWorld) / zScale;

        ArmPose(sprite, rot, facing, 0, body, zScale, fwd, side, w, role, out var phiL, out var scaleL);
        ArmPose(sprite, rot, facing, 1, body, zScale, fwd, side, w, role, out var phiR, out var scaleR);

        var front = facing < 2;
        var legGain = front ? role.LegGainFront : role.LegGainSide;
        var legAim = ToLocal(sprite, rot, Norm(fwd * (legGain * w) + Rest));
        var legBase = PhiFromAim(legAim);
        var spread = (front ? role.SpreadFront : role.SpreadSide) * w;

        RefreshExtra(rider, now);

        for (var s = 0; s < Specs.Length + rider.Extra.Count; s++)
        {
            var spec = s < Specs.Length ? Specs[s] : rider.Extra[s - Specs.Length];
            if (!TryIndex(rider.Uid, sprite, spec.Key, out var index))
                continue;

            if (!rider.LayerBase.ContainsKey(spec.Key))
            {
                if (!_sprite.TryGetLayer(ent, index, out var layer, false))
                    continue;

                rider.LayerBase[spec.Key] = (layer.Offset, layer.Rotation, layer.Scale);
            }

            var lb = rider.LayerBase[spec.Key];
            var offset = Vector2.Zero;
            var rotation = 0f;
            var scale = 1f;

            switch (spec.Group)
            {
                case Group.Head:
                    offset = headOffset;
                    rotation = tilt;
                    break;

                case Group.Arms:
                case Group.Hands:
                {
                    var far = spec.Group == Group.Hands
                              && ((facing == 2 && spec.Limb == 0) || (facing == 3 && spec.Limb == 1));
                    if (far)
                        break;

                    var phi = spec.Limb == 0 ? phiL : phiR;
                    scale = spec.Limb == 0 ? scaleL : scaleR;
                    rotation = phi;
                    offset = PivotOffset(Shoulders[facing, spec.Limb], phi, scale);
                    break;
                }

                default:
                {
                    var sign = spec.Limb == 0 ? 1f : -1f;
                    var phi = legBase + sign * (spread + LegSwing * swing * (front ? 1f : 0.45f));
                    rotation = phi;
                    offset = PivotOffset(Hips[facing, spec.Limb], phi, 1f);
                    break;
                }
            }

            _sprite.LayerSetOffset(ent, index, lb.Offset + offset);
            _sprite.LayerSetRotation(ent, index, lb.Rotation + new Angle(rotation));
            _sprite.LayerSetScale(ent, index, new Vector2(lb.Scale.X * scale, lb.Scale.Y * scale));
        }
    }

    private void ArmPose(SpriteComponent sprite, Angle rot, int facing, int limb, Vector2 body, float zScale,
        Vector2 fwd, Vector2 side, float w, Role role, out float phi, out float scale)
    {
        var shoulderRel = ToWorld(sprite, rot, PxToRel(Shoulders[facing, limb]));
        var shoulder = body + shoulderRel * zScale;
        var lateral = Vector2.Dot(shoulderRel, side) * role.GripLateral;
        var grip = fwd * role.GripFwd + side * lateral + Up * role.GripUp;

        var to = grip - shoulder;
        var dist = to.Length();
        var aim = ToLocal(sprite, rot, dist > 0.0001f ? to / dist : Rest);

        phi = Branch(aim, ArmCcw[facing, limb]) * w;

        var reach = Math.Clamp(dist / (ArmLength * zScale), ArmMin, ArmMax);
        scale = 1f + (reach - 1f) * w;
    }

    private void UpdateBikes(float frameTime)
    {
        var query = EntityQueryEnumerator<PitBikeComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out _, out var sprite))
        {
            var sign = TryComp(uid, out PitBikeDriftingComponent? drift) ? drift.Sign : 0;
            var target = sign * BikeSkid;

            if (!_bikeTilt.TryGetValue(uid, out var state))
            {
                if (sign == 0)
                    continue;

                state = (sprite.Rotation, 0f);
            }

            var tilt = state.Tilt + (target - state.Tilt) * MathF.Min(1f, frameTime * 8f);

            if (sign == 0 && MathF.Abs(tilt) < 0.003f)
            {
                _sprite.SetRotation((uid, sprite), state.Base);
                _bikeTilt.Remove(uid);
                continue;
            }

            _bikeTilt[uid] = (state.Base, tilt);
            _sprite.SetRotation((uid, sprite), state.Base + new Angle(tilt));
        }
    }
}

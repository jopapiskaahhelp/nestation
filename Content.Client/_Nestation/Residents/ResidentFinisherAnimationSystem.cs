// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared._Nestation.Residents;
using Content.Shared.Humanoid;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._Nestation.Residents;

public sealed partial class ResidentFinisherAnimationSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;

    private const float ArmLength = 0.31f;
    private const float ArmMin = 0.9f;
    private const float ArmMax = 1.4f;
    private const float MaxPull = 0.16f;
    private const float ArmSpread = 0.22f;
    private const float LegSpread = 0.18f;
    private const float StrideRate = 16f;
    private const float HeadRest = 0.22f;
    private const float HeadReach = 0.08f;
    private const float HeadMax = 0.24f;
    private const float HeadComfort = 0.12f;
    private const float MaxHeadPull = 0.30f;
    private const float FeastCycle = 1.7f;
    private const float HeadTiltMax = 0.32f;

    private static readonly Vector2 Up = new(0f, 1f);
    private static readonly Vector2 Rest = new(0f, -1f);
    private static readonly Vector2 NeckPx = new(16f, 12f);

    private enum Group : byte { Head, Arms, Hands, Legs, Feet }

    private readonly record struct Spec(HumanoidVisualLayers? EnumKey, string? StrKey, Group Group, int Limb);

    private static readonly Spec[] Specs = BuildSpecs();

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

    private sealed class Anim
    {
        public EntityUid Zombie;
        public EntityUid Victim;
        public ResidentFinisherKind Kind;
        public ResidentFinisherTiming T;
        public TimeSpan Start;
        public float Length;
        public Vector2 Dir;
        public Vector2 Side;
        public Angle ZombieRot;
        public Angle VictimRot;
        public int Facing;
        public float LegGain;
        public float FeedStart;
        public float StruggleStart;
        public bool Feast;
        public int Role;
        public float Phase;

        public List<(float T, Vector2 V)> ZombieOff = new();
        public List<(float T, float V)> ZombieScale = new();
        public List<(float T, Vector2 V)> HeadOff = new();

        public List<(float T, Vector2 V)> VictimOff = new();
        public List<(float T, Vector2 V)> VictimRel = new();
        public List<(float T, float V)> VictimScale = new();
        public List<(float T, float V)> Lock = new();

        public List<(float T, float V)> ArmScale = new();
        public List<(float T, float V)> PhiCcw = new();
        public List<(float T, float V)> PhiCw = new();
        public List<(float T, float V)> Grip = new();
        public List<(float T, Vector2 V)> GripPt = new();

        public List<(float T, float V)> Depth = new();
        public List<(float T, Vector2 V)> BitePt = new();
        public List<(float T, float V)> Feed = new();

        public List<(float T, float V)> LegK = new();
        public List<(float T, float V)> Stride = new();

        public (Vector2 Offset, Vector2 Scale)? ZombieBase;
        public (Vector2 Offset, Vector2 Scale)? VictimBase;
        public Dictionary<int, (Vector2 Offset, Angle Rotation, Vector2 Scale)> LayerBase = new();
    }

    private readonly List<Anim> _anims = new();

    private static Spec[] BuildSpecs()
    {
        var list = new List<Spec>();

        void E(HumanoidVisualLayers k, Group g, int limb = 0) => list.Add(new Spec(k, null, g, limb));
        void S(string k, Group g) => list.Add(new Spec(null, k, g, 0));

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

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<ResidentFinisherEvent>(OnFinisher);
        SubscribeNetworkEvent<ResidentFeastEvent>(OnFeast);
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

    private static float Tangent(float t0, float t1, float t2, float v0, float v1, float v2)
    {
        var h0 = t1 - t0;
        var h1 = t2 - t1;
        if (h0 < 0.0001f || h1 < 0.0001f)
            return 0f;

        var s0 = (v1 - v0) / h0;
        var s1 = (v2 - v1) / h1;
        if (s0 * s1 <= 0f)
            return 0f;

        var w0 = 2f * h1 + h0;
        var w1 = h1 + 2f * h0;
        return (w0 + w1) / (w0 / s0 + w1 / s1);
    }

    private static float Hermite(float t0, float t1, float p0, float p1, float m0, float m1, float e)
    {
        var h = MathF.Max(0.0001f, t1 - t0);
        var s = Math.Clamp((e - t0) / h, 0f, 1f);
        var s2 = s * s;
        var s3 = s2 * s;
        return (2f * s3 - 3f * s2 + 1f) * p0
               + (s3 - 2f * s2 + s) * h * m0
               + (3f * s2 - 2f * s3) * p1
               + (s3 - s2) * h * m1;
    }

    private static float TanF(List<(float T, float V)> k, int i)
    {
        if (i <= 0 || i >= k.Count - 1)
            return 0f;

        return Tangent(k[i - 1].T, k[i].T, k[i + 1].T, k[i - 1].V, k[i].V, k[i + 1].V);
    }

    private static float TanV(List<(float T, Vector2 V)> k, int i, bool y)
    {
        if (i <= 0 || i >= k.Count - 1)
            return 0f;

        return Tangent(k[i - 1].T, k[i].T, k[i + 1].T,
            y ? k[i - 1].V.Y : k[i - 1].V.X,
            y ? k[i].V.Y : k[i].V.X,
            y ? k[i + 1].V.Y : k[i + 1].V.X);
    }

    private static Vector2 SampleV(List<(float T, Vector2 V)> keys, float e)
    {
        if (keys.Count == 0)
            return Vector2.Zero;

        if (e <= keys[0].T)
            return keys[0].V;

        for (var i = 1; i < keys.Count; i++)
        {
            if (e > keys[i].T)
                continue;

            var a = keys[i - 1];
            var b = keys[i];
            return new Vector2(
                Hermite(a.T, b.T, a.V.X, b.V.X, TanV(keys, i - 1, false), TanV(keys, i, false), e),
                Hermite(a.T, b.T, a.V.Y, b.V.Y, TanV(keys, i - 1, true), TanV(keys, i, true), e));
        }

        return keys[^1].V;
    }

    private static float SampleF(List<(float T, float V)> keys, float e)
    {
        if (keys.Count == 0)
            return 0f;

        if (e <= keys[0].T)
            return keys[0].V;

        for (var i = 1; i < keys.Count; i++)
        {
            if (e > keys[i].T)
                continue;

            var a = keys[i - 1];
            var b = keys[i];
            return Hermite(a.T, b.T, a.V, b.V, TanF(keys, i - 1), TanF(keys, i), e);
        }

        return keys[^1].V;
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

    private void OnFinisher(ResidentFinisherEvent ev)
    {
        var zombie = GetEntity(ev.Zombie);
        var victim = GetEntity(ev.Victim);

        if (!TryComp(zombie, out SpriteComponent? zombieSprite) || !TryComp(victim, out SpriteComponent? victimSprite))
        {
            Log.Warning($"Resident finisher {ev.Kind}: у зомби или жертвы нет SpriteComponent на клиенте, анимация пропущена.");
            return;
        }

        Log.Info($"Resident finisher {ev.Kind}: анимация запущена.");

        for (var i = _anims.Count - 1; i >= 0; i--)
        {
            var old = _anims[i];
            if (old.Zombie == zombie || old.Zombie == victim || old.Victim == zombie || old.Victim == victim)
            {
                Restore(old);
                _anims.RemoveAt(i);
            }
        }

        var delta = _transform.GetWorldPosition(victim) - _transform.GetWorldPosition(zombie);
        var dir = delta.LengthSquared() > 0.0025f ? Vector2.Normalize(delta) : new Vector2(1f, 0f);
        var t = ResidentFinisherTimings.Get(ev.Kind);

        var anim = new Anim
        {
            Zombie = zombie,
            Victim = victim,
            Kind = ev.Kind,
            T = t,
            Start = _timing.CurTime,
            Dir = dir,
            Side = new Vector2(-dir.Y, dir.X),
            ZombieRot = dir.ToWorldAngle(),
            VictimRot = (-dir).ToWorldAngle(),
            Length = t.End + 0.25f,
        };

        var angle = (anim.ZombieRot + _eye.CurrentEye.Rotation).Reduced().FlipPositive();
        anim.Facing = SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, angle) switch
        {
            RsiDirection.South => 0,
            RsiDirection.North => 1,
            RsiDirection.East => 2,
            _ => 3,
        };

        Build(anim, zombieSprite);
        _anims.Add(anim);
    }

    private void Build(Anim a, SpriteComponent zombieSprite)
    {
        var t = a.T;
        var d = a.Dir;
        var u = Up;
        var reach = t.Reach;
        var ev = t.Event;
        var end = t.End;
        var gap = a.Kind == ResidentFinisherKind.Neck ? t.PullGap : t.Gap;

        var aim = new List<(float T, Vector2 V)>();

        void Zo(float tm, Vector2 val) => a.ZombieOff.Add((tm, val));
        void Zs(float tm, float val) => a.ZombieScale.Add((tm, val));
        void Ho(float tm, Vector2 val) => a.HeadOff.Add((tm, val));
        void Vr(float tm, Vector2 val) => a.VictimRel.Add((tm, val));
        void Vs(float tm, float val) => a.VictimScale.Add((tm, val));
        void Lk(float tm, float val) => a.Lock.Add((tm, val));
        void Am(float tm, float val) => a.ArmScale.Add((tm, val));
        void Aim(float tm, Vector2 val) => aim.Add((tm, val));
        void Gr(float tm, float val) => a.Grip.Add((tm, val));
        void Gp(float tm, Vector2 val) => a.GripPt.Add((tm, val));
        void Dp(float tm, float val) => a.Depth.Add((tm, val));
        void Bp(float tm, Vector2 val) => a.BitePt.Add((tm, val));
        void Fd(float tm, float val) => a.Feed.Add((tm, val));
        void Lg(float tm, float val) => a.LegK.Add((tm, val));
        void St(float tm, float val) => a.Stride.Add((tm, val));

        Zo(0f, Vector2.Zero);
        a.VictimOff.Add((0f, Vector2.Zero));
        Zs(0f, 1f);
        Ho(0f, Vector2.Zero);
        Vr(0f, d * gap);
        Vs(0f, 1f);
        Lk(0f, 0f);
        Am(0f, 1f);
        Aim(0f, Rest);
        Gr(0f, 0f);
        Gp(0f, u * 0.15f);
        Dp(0f, 0f);
        Bp(0f, u * 0.18f);
        Fd(0f, 0f);
        Lg(0f, 0f);
        St(0f, 0f);

        switch (a.Kind)
        {
            case ResidentFinisherKind.Pounce:
                a.FeedStart = reach;
                a.StruggleStart = reach + 0.35f;
                a.LegGain = 0.9f;

                Zo(0.10f, -d * 0.07f - u * 0.06f);
                Zo(0.22f, d * 0.40f + u * 0.34f);
                Zo(0.34f, d * 0.46f + u * 0.14f);
                Zo(reach, d * 0.46f - u * 0.05f);
                Zo(0.55f, d * 0.48f - u * 0.08f);
                Zo(end - 0.15f, d * 0.48f - u * 0.08f);
                Zo(end + 0.15f, Vector2.Zero);

                Zs(0.10f, 0.97f);
                Zs(0.22f, 1.16f);
                Zs(0.34f, 1.08f);
                Zs(reach, 1f);

                Ho(0.10f, -d * 0.04f);
                Ho(0.22f, d * 0.07f + u * 0.02f);
                Ho(0.34f, d * 0.04f);
                Ho(reach, Vector2.Zero);

                Vr(reach, d * 0.40f);
                Vr(0.55f, d * 0.34f);
                Vr(0.90f, d * 0.32f);
                Vr(end - 0.15f, d * 0.32f);
                Vr(end + 0.15f, d * gap);

                Lk(0.28f, 0f);
                Lk(reach, 1f);
                Lk(end + 0.12f, 1f);

                Aim(0.10f, Norm(-d * 0.3f + Rest));
                Aim(0.22f, Norm(d + u * 0.45f));
                Aim(0.34f, Norm(d + u * 0.1f));
                Aim(reach, Norm(d - u * 0.1f));
                Aim(end - 0.2f, Norm(d - u * 0.1f));
                Aim(end + 0.1f, Rest);

                Am(0.10f, 0.95f);
                Am(0.22f, 1.3f);
                Am(0.34f, 1.25f);
                Am(reach, 1.15f);
                Am(end - 0.2f, 1.1f);
                Am(end + 0.1f, 1f);

                Gr(0.20f, 0f);
                Gr(0.34f, 0.85f);
                Gr(reach + 0.05f, 1f);
                Gr(end - 0.25f, 1f);
                Gr(end - 0.02f, 0f);

                Gp(0.35f, u * 0.12f);
                Gp(reach + 0.10f, -d * 0.08f);

                Bp(0.30f, u * 0.18f);
                Bp(reach + 0.10f, -d * 0.10f);

                Dp(0.30f, 0.2f);
                Dp(reach + 0.10f, 0.75f);
                Dp(reach + 0.40f, 1f);
                Dp(end - 0.30f, 1f);
                Dp(end - 0.05f, 0.2f);
                Dp(end + 0.10f, 0f);

                Fd(reach + 0.15f, 0f);
                Fd(reach + 0.45f, 1f);
                Fd(end - 0.30f, 1f);
                Fd(end - 0.05f, 0f);

                Lg(0.10f, -0.35f);
                Lg(0.22f, -0.5f);
                Lg(0.34f, 0.3f);
                Lg(reach, 0.7f);
                Lg(0.65f, 0.25f);
                Lg(0.90f, 0.15f);
                Lg(end - 0.2f, 0.15f);
                Lg(end + 0.1f, 0f);
                break;

            case ResidentFinisherKind.Neck:
                a.FeedStart = ev;
                a.StruggleStart = ev;
                a.LegGain = 0.7f;

                Zo(0.12f, -d * 0.05f);
                Zo(0.30f, d * 0.30f + u * 0.02f);
                Zo(reach, d * 0.36f);
                Zo(0.72f, d * 0.20f);
                Zo(ev, d * 0.30f);
                Zo(1.10f, d * 0.28f);
                Zo(end - 0.10f, d * 0.28f);
                Zo(end + 0.15f, Vector2.Zero);

                Zs(0.30f, 1.05f);
                Zs(reach, 1f);

                Ho(0.12f, -d * 0.03f);
                Ho(0.30f, d * 0.05f);
                Ho(reach, Vector2.Zero);
                Ho(ev - 0.20f, -d * 0.05f);
                Ho(ev, Vector2.Zero);

                Vr(reach, d * 0.49f);
                Vr(0.72f, d * 0.29f);
                Vr(ev, d * 0.25f);
                Vr(1.10f, d * 0.27f);
                Vr(end - 0.35f, d * 0.27f);
                Vr(end - 0.05f, d * 0.32f - u * 0.08f);
                Vr(end + 0.15f, d * gap);

                Lk(0.28f, 0f);
                Lk(0.46f, 1f);
                Lk(end + 0.12f, 1f);

                Aim(0.12f, Norm(-d * 0.3f + Rest));
                Aim(0.30f, Norm(d + u * 0.2f));
                Aim(reach, Norm(d + u * 0.25f));
                Aim(ev, Norm(d + u * 0.3f));
                Aim(end - 0.2f, Norm(d + u * 0.3f));
                Aim(end + 0.1f, Rest);

                Am(0.12f, 0.95f);
                Am(0.30f, 1.25f);
                Am(reach, 1.15f);
                Am(ev, 1.05f);
                Am(end - 0.2f, 1.05f);
                Am(end + 0.1f, 1f);

                Gr(0.22f, 0f);
                Gr(0.42f, 1f);
                Gr(end - 0.30f, 1f);
                Gr(end - 0.05f, 0f);

                Gp(end - 0.35f, u * 0.15f);
                Gp(end - 0.05f, u * 0.02f);

                Bp(end - 0.35f, u * 0.18f);
                Bp(end - 0.05f, u * 0.08f);

                Dp(ev - 0.25f, 0f);
                Dp(ev, 0.7f);
                Dp(ev + 0.35f, 1f);
                Dp(end - 0.35f, 1f);
                Dp(end - 0.10f, 0.25f);
                Dp(end + 0.10f, 0f);

                Fd(ev, 0f);
                Fd(ev + 0.20f, 1f);
                Fd(end - 0.35f, 1f);
                Fd(end - 0.10f, 0f);

                Lg(0.12f, -0.3f);
                Lg(0.30f, 0.9f);
                Lg(reach, 0.3f);
                Lg(0.80f, 0f);

                St(0.12f, 0f);
                St(0.18f, 0.4f);
                St(0.40f, 0.4f);
                St(0.55f, 0f);
                break;

            default:
                a.FeedStart = ev;
                a.StruggleStart = ev + 0.25f;
                a.LegGain = 0.8f;

                Zo(0.12f, -d * 0.07f - u * 0.04f);
                Zo(0.30f, d * 0.28f + u * 0.03f);
                Zo(reach, d * 0.34f);
                Zo(0.62f, d * 0.14f);
                Zo(0.72f, d * 0.10f + u * 0.04f);
                Zo(0.80f, d * 0.34f - u * 0.04f);
                Zo(ev, d * 0.48f - u * 0.08f);
                Zo(1.00f, d * 0.51f - u * 0.08f);
                Zo(1.25f, d * 0.50f - u * 0.08f);
                Zo(end - 0.10f, d * 0.50f - u * 0.08f);
                Zo(end + 0.15f, Vector2.Zero);

                Zs(0.30f, 1.05f);
                Zs(reach, 1f);
                Zs(0.72f, 1.04f);
                Zs(ev, 1f);

                Ho(0.12f, -d * 0.03f);
                Ho(0.30f, d * 0.05f);
                Ho(reach, d * 0.02f);
                Ho(0.62f, -d * 0.05f + u * 0.05f);
                Ho(0.72f, -d * 0.06f + u * 0.06f);
                Ho(0.80f, d * 0.06f - u * 0.04f);
                Ho(ev, d * 0.04f - u * 0.05f);
                Ho(1.05f, Vector2.Zero);

                Vr(reach, d * 0.42f);
                Vr(0.62f, d * 0.20f + u * 0.30f);
                Vr(0.72f, d * 0.10f + u * 0.52f);
                Vr(0.80f, d * 0.28f + u * 0.22f);
                Vr(ev, d * 0.32f);
                Vr(ev + 0.08f, d * 0.37f);
                Vr(ev + 0.25f, d * 0.30f);
                Vr(end - 0.35f, d * 0.30f);
                Vr(end + 0.15f, d * gap);

                Vs(reach, 1f);
                Vs(0.62f, 1.15f);
                Vs(0.72f, 1.3f);
                Vs(0.80f, 1.15f);
                Vs(ev, 1f);

                Lk(0.30f, 0f);
                Lk(reach, 1f);
                Lk(end + 0.12f, 1f);

                Aim(0.12f, Norm(-d * 0.3f + Rest));
                Aim(0.30f, Norm(d + u * 0.1f));
                Aim(reach, Norm(d + u * 0.1f));
                Aim(0.62f, Norm(d * 0.3f + u * 0.95f));
                Aim(0.72f, Norm(d * 0.2f + u));
                Aim(0.80f, Norm(d * 0.8f - u * 0.1f));
                Aim(ev, Norm(d - u * 0.2f));
                Aim(ev + 0.15f, Norm(d - u * 0.1f));
                Aim(end - 0.2f, Norm(d - u * 0.1f));
                Aim(end + 0.1f, Rest);

                Am(0.12f, 0.95f);
                Am(0.30f, 1.25f);
                Am(reach, 1.2f);
                Am(0.72f, 1.3f);
                Am(ev, 1.25f);
                Am(end - 0.2f, 1.2f);
                Am(end + 0.1f, 1f);

                Gr(0.20f, 0f);
                Gr(0.40f, 1f);
                Gr(end - 0.25f, 1f);
                Gr(end - 0.02f, 0f);

                Gp(reach, u * 0.10f);
                Gp(0.72f, Vector2.Zero);
                Gp(ev - 0.02f, -d * 0.04f);
                Gp(ev + 0.10f, -d * 0.10f);

                Bp(0.80f, u * 0.18f);
                Bp(ev + 0.12f, -d * 0.10f);

                Dp(ev, 0f);
                Dp(ev + 0.20f, 0.7f);
                Dp(ev + 0.60f, 1f);
                Dp(end - 0.30f, 1f);
                Dp(end - 0.05f, 0.2f);
                Dp(end + 0.10f, 0f);

                Fd(ev + 0.30f, 0f);
                Fd(ev + 0.60f, 1f);
                Fd(end - 0.30f, 1f);
                Fd(end - 0.05f, 0f);

                Lg(0.12f, -0.3f);
                Lg(0.30f, 0.8f);
                Lg(reach, 0.3f);
                Lg(0.62f, 0f);
                Lg(0.80f, 0.5f);
                Lg(ev, 0.35f);
                Lg(1.15f, 0.15f);
                Lg(end - 0.2f, 0.15f);
                Lg(end + 0.1f, 0f);

                St(0.12f, 0f);
                St(0.18f, 0.4f);
                St(0.40f, 0.4f);
                St(0.52f, 0f);
                St(0.76f, 0f);
                St(0.80f, 0.3f);
                St(0.88f, 0f);
                break;
        }

        var fin = end + 0.25f;
        Zo(fin, Vector2.Zero);
        a.VictimOff.Add((fin, Vector2.Zero));
        Zs(fin, 1f);
        Ho(fin, Vector2.Zero);
        Vs(fin, 1f);
        Lk(fin, 0f);
        Am(fin, 1f);
        Gr(fin, 0f);
        Dp(fin, 0f);
        Fd(fin, 0f);
        Lg(fin, 0f);
        St(fin, 0f);

        foreach (var (at, dir) in aim)
        {
            var local = ToLocal(zombieSprite, a.ZombieRot, dir);
            a.PhiCcw.Add((at, Branch(local, true)));
            a.PhiCw.Add((at, Branch(local, false)));
        }
    }

    private void Restore(Anim a)
    {
        if (a.ZombieBase is { } zb && TryComp(a.Zombie, out SpriteComponent? zombieSprite))
        {
            _sprite.SetOffset((a.Zombie, zombieSprite), zb.Offset);
            _sprite.SetScale((a.Zombie, zombieSprite), zb.Scale);

            foreach (var (index, b) in a.LayerBase)
            {
                if (!_sprite.TryGetLayer((a.Zombie, zombieSprite), index, out _, false))
                    continue;

                _sprite.LayerSetOffset((a.Zombie, zombieSprite), index, b.Offset);
                _sprite.LayerSetRotation((a.Zombie, zombieSprite), index, b.Rotation);
                _sprite.LayerSetScale((a.Zombie, zombieSprite), index, b.Scale);
            }
        }

        if (a.VictimBase is { } vb && TryComp(a.Victim, out SpriteComponent? victimSprite))
        {
            _sprite.SetOffset((a.Victim, victimSprite), vb.Offset);
            _sprite.SetScale((a.Victim, victimSprite), vb.Scale);
        }
    }

    private bool TryIndex(EntityUid uid, SpriteComponent sprite, Spec spec, out int index)
    {
        if (spec.EnumKey is { } key)
            return _sprite.LayerMapTryGet((uid, sprite), key, out index, false);

        return _sprite.LayerMapTryGet((uid, sprite), spec.StrKey!, out index, false);
    }

    private static float Beat(Anim a, float e)
    {
        if (e < a.FeedStart)
            return 0f;

        var phase = (e - a.FeedStart) % a.T.Bite / a.T.Bite;
        if (phase < 0.12f)
            return Smooth(phase / 0.12f);

        if (phase < 0.5f)
            return 1f - 0.7f * Smooth((phase - 0.12f) / 0.38f);

        return 0.3f * (1f - Smooth((phase - 0.5f) / 0.5f));
    }

    private Vector2 VictimStruggle(Anim a, float e)
    {
        var t = a.T;
        var amp = 0f;
        var freq = 22f;

        if (a.Kind == ResidentFinisherKind.Neck && e > t.Reach && e < t.Event)
        {
            amp = 0.06f * Smooth((e - t.Reach) / 0.08f) * Smooth((t.Event - e) / 0.08f);
            freq = 35f;
        }
        else if (a.Kind == ResidentFinisherKind.Slam && e > t.Reach && e < t.Event)
        {
            amp = 0.035f * Smooth((e - t.Reach) / 0.1f) * Smooth((t.Event - 0.08f - e) / 0.1f);
            freq = 26f;
        }
        else
        {
            var stop = a.Kind == ResidentFinisherKind.Neck ? t.End - 0.35f : t.End - 0.2f;
            if (e >= a.StruggleStart && e <= stop)
            {
                var span = MathF.Max(0.1f, t.End - a.FeedStart);
                var baseAmp = (a.Kind == ResidentFinisherKind.Neck ? 0.12f : 0.1f) * (1f - (e - a.FeedStart) / span * 0.7f);
                amp = baseAmp * Smooth((e - a.StruggleStart) / 0.15f) * Smooth((stop - e) / 0.2f);
            }
        }

        return amp > 0f ? a.Side * (amp * MathF.Sin(e * freq)) : Vector2.Zero;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_anims.Count == 0)
            return;

        var now = _timing.CurTime;

        for (var i = _anims.Count - 1; i >= 0; i--)
        {
            var a = _anims[i];
            var e = (float) (now - a.Start).TotalSeconds;

            if (e > a.Length
                || TerminatingOrDeleted(a.Zombie)
                || TerminatingOrDeleted(a.Victim)
                || !TryComp(a.Zombie, out SpriteComponent? zombieSprite)
                || !TryComp(a.Victim, out SpriteComponent? victimSprite))
            {
                Restore(a);
                _anims.RemoveAt(i);
                continue;
            }

            if (a.Feast)
                ApplyFeast(a, e, zombieSprite);
            else
                Apply(a, e, zombieSprite, victimSprite);
        }
    }

    private void ArmPose(Anim a, SpriteComponent zs, int limb, float e, Vector2 zombieOff, float zScale,
        float armKey, Vector2 grip, float gripW, out float phi, out float scale)
    {
        var ccw = ArmCcw[a.Facing, limb];
        phi = SampleF(ccw ? a.PhiCcw : a.PhiCw, e);
        scale = armKey;

        if (gripW > 0.01f)
        {
            var shoulder = zombieOff + zScale * ToWorld(zs, a.ZombieRot, PxToRel(Shoulders[a.Facing, limb]));
            var target = grip + a.Side * (limb == 0 ? 0.045f : -0.045f);
            var to = target - shoulder;
            var dist = to.Length();

            if (dist > 0.01f)
            {
                var phiIk = PhiFromAim(ToLocal(zs, a.ZombieRot, to / dist));
                phi += Wrap(phiIk - phi) * gripW;

                var scaleIk = Math.Clamp(dist / (ArmLength * zScale), ArmMin, ArmMax);
                scale = armKey + (scaleIk - armKey) * gripW;
            }
        }

        phi += (ccw ? ArmSpread : -ArmSpread) * (1f - 0.7f * gripW) * MathF.Min(1f, MathF.Abs(phi) / 0.5f);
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

    private void OnFeast(ResidentFeastEvent ev)
    {
        var victim = GetEntity(ev.Victim);
        if (!TryComp(victim, out SpriteComponent? victimSprite))
            return;

        for (var i = _anims.Count - 1; i >= 0; i--)
        {
            var old = _anims[i];
            if (old.Victim == victim || old.Zombie == victim)
            {
                Restore(old);
                _anims.RemoveAt(i);
            }
        }

        var count = Math.Min(ev.Zombies.Length, ev.Dirs.Length);
        for (var i = 0; i < count; i++)
        {
            var zombie = GetEntity(ev.Zombies[i]);
            if (!TryComp(zombie, out SpriteComponent? zombieSprite))
                continue;

            for (var j = _anims.Count - 1; j >= 0; j--)
            {
                var old = _anims[j];
                if (old.Zombie == zombie || old.Victim == zombie)
                {
                    Restore(old);
                    _anims.RemoveAt(j);
                }
            }

            var dir = ev.Dirs[i];
            var anim = new Anim
            {
                Zombie = zombie,
                Victim = victim,
                Kind = ResidentFinisherKind.Pounce,
                T = ResidentFinisherTimings.Get(ResidentFinisherKind.Pounce),
                Start = _timing.CurTime,
                Dir = dir,
                Side = new Vector2(-dir.Y, dir.X),
                ZombieRot = dir.ToWorldAngle(),
                VictimRot = (-dir).ToWorldAngle(),
                Length = ResidentFeastTimings.Total + 0.25f,
                Feast = true,
                Role = i,
                Phase = i * 0.37f,
            };

            anim.Facing = FacingOf(anim.ZombieRot);
            BuildFeast(anim, zombieSprite);
            _anims.Add(anim);
        }
    }

    private void BuildFeast(Anim a, SpriteComponent zombieSprite)
    {
        var d = a.Dir;
        var u = Up;
        var approach = ResidentFeastTimings.Approach;
        var standStart = ResidentFeastTimings.StandStart;
        var standEnd = ResidentFeastTimings.StandEnd;
        var feedEnd = ResidentFeastTimings.FeedEnd;
        var total = ResidentFeastTimings.Total;
        var middle = a.Role == 0;

        var lean = middle ? 0.14f : 0.28f;
        var drop = middle ? 0.12f : 0.10f;
        var crouch = d * lean - u * drop;
        var upright = d * 0.04f + u * 0.02f;

        var aim = new List<(float T, Vector2 V)>
        {
            (0f, Rest),
            (0.25f, Norm(-d * 0.3f + Rest)),
            (0.65f, Norm(d + u * 0.3f)),
            (approach, Norm(d - u * 0.2f)),
            (feedEnd, Norm(d - u * 0.2f)),
            (total, Rest),
        };

        a.ZombieOff.Add((0f, Vector2.Zero));
        a.ZombieOff.Add((0.25f, -d * 0.05f - u * 0.03f));
        a.ZombieOff.Add((0.65f, d * (lean + 0.06f) + u * 0.04f));
        a.ZombieOff.Add((approach, crouch));

        a.ZombieScale.Add((0f, 1f));

        if (middle)
        {
            a.ZombieOff.Add((standStart, crouch));
            a.ZombieOff.Add((standEnd, upright));
            a.ZombieOff.Add((feedEnd, upright));
            a.ZombieScale.Add((standStart, 1f));
            a.ZombieScale.Add((standEnd, 1.05f));
            a.ZombieScale.Add((feedEnd, 1.05f));
        }
        else
        {
            a.ZombieOff.Add((feedEnd, crouch));
        }

        a.ZombieOff.Add((total, Vector2.Zero));
        a.ZombieOff.Add((total + 0.25f, Vector2.Zero));
        a.ZombieScale.Add((total, 1f));
        a.ZombieScale.Add((total + 0.25f, 1f));

        a.ArmScale.Add((0f, 1f));
        a.ArmScale.Add((0.65f, 1.2f));
        a.ArmScale.Add((approach, 1.1f));
        a.ArmScale.Add((feedEnd, 1.1f));
        a.ArmScale.Add((total, 1f));
        a.ArmScale.Add((total + 0.25f, 1f));

        foreach (var (at, vec) in aim)
        {
            var local = ToLocal(zombieSprite, a.ZombieRot, vec);
            a.PhiCcw.Add((at, Branch(local, true)));
            a.PhiCw.Add((at, Branch(local, false)));
        }
    }

    private static float DipPulse(float p)
    {
        if (p < 0.15f)
            return 0.3f + 0.7f * Smooth(p / 0.15f);

        if (p < 0.45f)
            return 1f;

        if (p < 0.65f)
            return 1f - 0.7f * Smooth((p - 0.45f) / 0.2f);

        return 0.3f;
    }

    private Vector2 FeastHand(Anim a, int limb, float e, float cycle, Vector2 center, Vector2 mouth, Vector2 zombieOff, float stand)
    {
        var d = a.Dir;
        var q = cycle + limb * 0.5f;
        var p = q - MathF.Floor(q);

        var body = center + a.Side * (limb == 0 ? 0.16f : -0.16f) - d * 0.06f;
        var held = zombieOff + d * 0.2f + Up * 0.03f;
        var grab = Vector2.Lerp(body, held, stand);
        var pull = grab - d * 0.08f + Up * 0.03f;

        if (p < 0.30f)
            return Vector2.Lerp(mouth, grab, Smooth(p / 0.30f));

        if (p < 0.45f)
            return Vector2.Lerp(grab, pull, Smooth((p - 0.30f) / 0.15f));

        if (p < 0.75f)
            return Vector2.Lerp(pull, mouth, Smooth((p - 0.45f) / 0.30f));

        return mouth + Up * (0.012f * MathF.Sin(e * 30f));
    }

    private void ApplyFeast(Anim a, float e, SpriteComponent zombieSprite)
    {
        a.ZombieBase ??= (zombieSprite.Offset, zombieSprite.Scale);

        var zEnt = (a.Zombie, zombieSprite);
        var d = a.Dir;
        var feedT = e - ResidentFeastTimings.Approach;
        var w = Smooth(feedT / 0.4f) * (1f - Smooth((e - ResidentFeastTimings.FeedEnd) / 0.3f));
        var stand = a.Role == 0
            ? Smooth((e - ResidentFeastTimings.StandStart) / (ResidentFeastTimings.StandEnd - ResidentFeastTimings.StandStart))
            : 0f;

        var cycle = a.Phase + MathF.Max(0f, feedT) / FeastCycle;
        var pulse = DipPulse(cycle - MathF.Floor(cycle));

        var zombieOff = SampleV(a.ZombieOff, e) + (d * 0.02f - Up * 0.025f) * (pulse * w * (1f - stand));
        var zScale = MathF.Max(0.5f, SampleF(a.ZombieScale, e));
        var armKey = SampleF(a.ArmScale, e);

        var center = _transform.GetWorldPosition(a.Victim) - _transform.GetWorldPosition(a.Zombie);

        _sprite.SetOffset(zEnt, a.ZombieBase.Value.Offset + ToLocal(zombieSprite, a.ZombieRot, zombieOff));
        _sprite.SetScale(zEnt, a.ZombieBase.Value.Scale * zScale);

        var headRest = zombieOff + new Vector2(0f, HeadRest * zScale);
        var toBite = center - d * 0.03f - headRest;
        var biteDist = toBite.Length();
        var stretch = biteDist > HeadReach
            ? toBite / biteDist * MathF.Min(biteDist - HeadReach, HeadMax)
            : Vector2.Zero;

        var depth = w * (1f - stand * 0.85f) * pulse;
        var chew = Up * (0.012f * MathF.Sin(e * 28f) * w * (1f - pulse));
        var headWorld = stretch * depth + chew;
        var tilt = a.Facing == 2 ? -HeadTiltMax * depth : a.Facing == 3 ? HeadTiltMax * depth : 0f;
        var headOffset = PivotOffset(NeckPx, tilt, 1f) + ToLocal(zombieSprite, a.ZombieRot, headWorld) / zScale;

        var mouth = zombieOff + new Vector2(0f, (HeadRest - 0.05f) * zScale) + headWorld + d * 0.05f;
        var handL = FeastHand(a, 0, e, cycle, center, mouth, zombieOff, stand);
        var handR = FeastHand(a, 1, e, cycle, center, mouth, zombieOff, stand);

        ArmPose(a, zombieSprite, 0, e, zombieOff, zScale, armKey, handL, w, out var phiL, out var scaleL);
        ArmPose(a, zombieSprite, 1, e, zombieOff, zScale, armKey, handR, w, out var phiR, out var scaleR);

        var stride = e < ResidentFeastTimings.Approach + 0.1f ? 0.4f * (1f - Smooth((e - 0.5f) / 0.4f)) : 0f;

        WriteLayers(a, zombieSprite, headOffset, tilt, phiL, scaleL, phiR, scaleR, 0f, stride, e);
    }

    private void Apply(Anim a, float e, SpriteComponent zombieSprite, SpriteComponent victimSprite)
    {
        a.ZombieBase ??= (zombieSprite.Offset, zombieSprite.Scale);
        a.VictimBase ??= (victimSprite.Offset, victimSprite.Scale);

        var zEnt = (a.Zombie, zombieSprite);
        var vEnt = (a.Victim, victimSprite);

        var feed = Math.Clamp(SampleF(a.Feed, e), 0f, 1f);
        var beat = feed > 0f ? Beat(a, e) : 0f;

        var zombieOff = SampleV(a.ZombieOff, e) + (a.Dir * 0.015f - Up * 0.03f) * (beat * feed);
        var zScale = MathF.Max(0.5f, SampleF(a.ZombieScale, e));
        var armKey = SampleF(a.ArmScale, e);

        var delta = _transform.GetWorldPosition(a.Victim) - _transform.GetWorldPosition(a.Zombie);
        var lockW = Math.Clamp(SampleF(a.Lock, e), 0f, 1f);
        var gripW = Math.Clamp(SampleF(a.Grip, e), 0f, 1f);

        var center = delta + SampleV(a.VictimOff, e);
        if (lockW > 0f)
            center = Vector2.Lerp(center, zombieOff + SampleV(a.VictimRel, e), lockW);

        center += VictimStruggle(a, e);

        var gripOff = SampleV(a.GripPt, e);
        if (gripW > 0.01f)
        {
            var mid = (PxToRel(Shoulders[a.Facing, 0]) + PxToRel(Shoulders[a.Facing, 1])) * 0.5f;
            var shoulder = zombieOff + zScale * ToWorld(zombieSprite, a.ZombieRot, mid);
            var to = center + gripOff - shoulder;
            var dist = to.Length();
            var max = ArmLength * zScale * ArmMax;
            if (dist > max)
                center -= to / dist * (MathF.Min(dist - max, MaxPull) * gripW);
        }

        var depth = Math.Clamp(SampleF(a.Depth, e), 0f, 1f);
        var chomp = 1f - feed * 0.3f * (1f - beat);
        var reachK = depth * chomp;
        var headRest = zombieOff + new Vector2(0f, HeadRest * zScale);
        var biteOff = SampleV(a.BitePt, e);

        if (depth > 0.01f)
        {
            var pullVec = center + biteOff - headRest;
            var pullDist = pullVec.Length();
            var excess = pullDist - HeadReach - HeadComfort;
            if (excess > 0f && pullDist > 0.001f)
                center -= pullVec / pullDist * (MathF.Min(excess, MaxHeadPull) * depth);
        }

        var victimOff = center - delta;
        var victimScale = MathF.Max(0.5f, SampleF(a.VictimScale, e));

        _sprite.SetOffset(zEnt, a.ZombieBase.Value.Offset + ToLocal(zombieSprite, a.ZombieRot, zombieOff));
        _sprite.SetScale(zEnt, a.ZombieBase.Value.Scale * zScale);
        _sprite.SetOffset(vEnt, a.VictimBase.Value.Offset + ToLocal(victimSprite, a.VictimRot, victimOff));
        _sprite.SetScale(vEnt, a.VictimBase.Value.Scale * victimScale);

        var toBite = center + biteOff - headRest;
        var biteDist = toBite.Length();
        var stretch = biteDist > HeadReach
            ? toBite / biteDist * MathF.Min(biteDist - HeadReach, HeadMax)
            : Vector2.Zero;

        var headWorld = SampleV(a.HeadOff, e) + stretch * reachK;
        var tilt = a.Facing == 2 ? -HeadTiltMax * reachK : a.Facing == 3 ? HeadTiltMax * reachK : 0f;
        var headOffset = PivotOffset(NeckPx, tilt, 1f) + ToLocal(zombieSprite, a.ZombieRot, headWorld) / zScale;

        var grip = center + gripOff;
        ArmPose(a, zombieSprite, 0, e, zombieOff, zScale, armKey, grip, gripW, out var phiL, out var scaleL);
        ArmPose(a, zombieSprite, 1, e, zombieOff, zScale, armKey, grip, gripW, out var phiR, out var scaleR);

        WriteLayers(a, zombieSprite, headOffset, tilt, phiL, scaleL, phiR, scaleR, SampleF(a.LegK, e), SampleF(a.Stride, e), e);
    }

    private void WriteLayers(Anim a, SpriteComponent zombieSprite, Vector2 headOffset, float tilt,
        float phiL, float scaleL, float phiR, float scaleR, float legK, float stride, float e)
    {
        var zEnt = (a.Zombie, zombieSprite);
        var legActive = MathF.Abs(legK) > 0.01f || MathF.Abs(stride) > 0.01f;
        var legAim = ToLocal(zombieSprite, a.ZombieRot, Norm(a.Dir * (a.LegGain * legK) + Rest));
        var step = stride * MathF.Sin(e * StrideRate);

        for (var s = 0; s < Specs.Length; s++)
        {
            var spec = Specs[s];
            if (!TryIndex(a.Zombie, zombieSprite, spec, out var index))
                continue;

            if (!a.LayerBase.ContainsKey(index))
            {
                if (!_sprite.TryGetLayer(zEnt, index, out var layer, false))
                    continue;

                a.LayerBase[index] = (layer.Offset, layer.Rotation, layer.Scale);
            }

            var b = a.LayerBase[index];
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
                              && ((a.Facing == 2 && spec.Limb == 0) || (a.Facing == 3 && spec.Limb == 1));
                    if (far)
                        break;

                    var phi = spec.Limb == 0 ? phiL : phiR;
                    scale = spec.Limb == 0 ? scaleL : scaleR;
                    rotation = phi;
                    offset = PivotOffset(Shoulders[a.Facing, spec.Limb], phi, scale);
                    break;
                }

                default:
                {
                    if (!legActive)
                        break;

                    var sign = spec.Limb == 0 ? 1f : -1f;
                    var phi = PhiFromAim(Rotate(legAim, LegSpread * sign)) + sign * step;
                    rotation = phi;
                    offset = PivotOffset(Hips[a.Facing, spec.Limb], phi, 1f);
                    break;
                }
            }

            _sprite.LayerSetOffset(zEnt, index, b.Offset + offset);
            _sprite.LayerSetRotation(zEnt, index, b.Rotation + new Angle(rotation));
            _sprite.LayerSetScale(zEnt, index, new Vector2(b.Scale.X * scale, b.Scale.Y * scale));
        }
    }
}

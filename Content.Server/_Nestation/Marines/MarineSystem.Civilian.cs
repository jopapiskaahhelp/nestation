// Nestation New City CC BY-NC 3.0
using System.Numerics;
using Content.Shared.Chat;
using Content.Shared.Explosion.Components;
using Content.Shared.Light.Components;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Nestation.Marines;

public sealed partial class MarineSystem
{
    private static readonly string[] TalkEmotes =
    {
        "что-то тихо говорит",
        "кивает в ответ",
        "качает головой",
        "жестикулирует",
        "вздыхает и что-то шепчет",
        "негромко смеётся",
        "понизив голос, делится новостями",
        "озабоченно хмурится",
    };

    private static readonly string[] GunPhrases =
    {
        "Бежим!",
        "Стреляют! Бежим отсюда!",
        "Прячьтесь!",
        "Скорее, уходим!",
        "Не стойте, бегите!",
        "Только не пули, бегите!",
    };

    private static readonly string[] BlastNearPhrases =
    {
        "Мои уши...",
        "Я ничего не слышу!",
        "Боже, что это было?!",
        "В ушах звенит...",
    };

    private static readonly string[] BlastFarPhrases =
    {
        "Они бомбят нас!",
        "Это взрыв! Прячьтесь!",
        "Они опять бомбят город!",
        "Всё трясётся! Бежим!",
    };

    private static readonly Vector2[] BaseWaypointsSupply =
    {
        new(-71.5f, 126.5f), new(-72.5f, 124.5f), new(-73.5f, 120.5f),
        new(-69.5f, 124.5f), new(-78.5f, 126.5f),
    };

    private static readonly Vector2[] BaseWaypointsMedbay =
    {
        new(-72.5f, 113.5f), new(-68.5f, 110.5f), new(-73.5f, 109.5f),
        new(-78.5f, 111.5f),
    };

    private static readonly Vector2[] BaseWaypointsEngineering =
    {
        new(-85.5f, 136.5f), new(-84.5f, 133.5f), new(-87.5f, 135.5f),
        new(-83.5f, 134.5f),
    };

    private static readonly Vector2[] BaseWaypointsCommand =
    {
        new(-86.5f, 117.5f), new(-83.5f, 119.5f), new(-85.5f, 112.5f),
        new(-84.5f, 110.5f), new(-86.5f, 114.5f),
    };

    private static readonly Vector2[] BaseWaypointsPatrol =
    {
        new(-78.5f, 142.5f), new(-71.5f, 142.5f), new(-71.5f, 135.5f),
        new(-78.5f, 133.5f), new(-78.5f, 124.5f), new(-72.5f, 125.5f),
        new(-78.5f, 115.5f), new(-78.5f, 104.5f), new(-75.5f, 103.5f),
        new(-82.5f, 103.5f),
    };

    private static readonly string[] BaseChatterSupply =
    {
        "Проверяю накладные — новая партия боеприпасов по расписанию каждые 5 минут.",
        "Бойцы, забирайте патроны и гранаты с грузового лифта в Карго!",
        "Консоль снабжения работает, кредиты начисляются за флаги и поставки.",
        "Сверяю остатки боекомплекта к L6 SAW и Lecter.",
    };

    private static readonly string[] BaseChatterMedbay =
    {
        "Госпиталь готов к приёму раненых с передовой.",
        "Проверяю дефибрилляторы и запас боевых медипенов.",
        "Если кого-то подстрелят — тащите сюда, быстро поставим на ноги!",
    };

    private static readonly string[] BaseChatterEngineering =
    {
        "Генераторы базы в норме, напряжение стабильное.",
        "Проверяю питание ворот и систем связи.",
        "Системы жизнеобеспечения базы работают штатно.",
    };

    private static readonly string[] BaseChatterCommand =
    {
        "Связь с передовыми отделениями устойчивая, следим за картой Хаджина.",
        "Данные разведки поступают: северяне укрепились на южной базе.",
        "Офицер может рисовать приказы прямо на тактической карте!",
    };

    private static readonly string[] BaseChatterPatrol =
    {
        "Проверяем снаряжение перед выходом, держитесь рядом с отрядом.",
        "Скоро на фронте будет жарко — проверяйте магазины и фонарики!",
        "В секторе Карго каждые 5 минут сбрасывают свежие боеприпасы.",
        "Гарнизон на чеку, периметр базы чист.",
    };

    private void ThinkBaseStaff(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        comp.Home ??= pos;
        comp.Running = false;

        var xform = Transform(uid);
        if (xform.GridUid is not { } gridUid)
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        // Keep Base Staff strictly inside South Korean FOB Base (grid-local Y >= 101 — works under any random map offset/rotation!)
        var localPos = xform.LocalPosition;
        if (localPos.Y < 101f)
        {
            var returnWorld = _transform.ToMapCoordinates(new EntityCoordinates(gridUid, new Vector2(-78.5f, 115.5f))).Position;
            Steer(uid, comp, pos, returnWorld, Vector2.Zero, map, now);
            if (comp.MoveDir != Vector2.Zero)
                _transform.SetWorldRotation(uid, comp.MoveDir.ToWorldAngle());
            return;
        }

        var waypoints = comp.BaseStaffRole switch
        {
            "supply" => BaseWaypointsSupply,
            "medbay" => BaseWaypointsMedbay,
            "engineering" => BaseWaypointsEngineering,
            "command" => BaseWaypointsCommand,
            _ => BaseWaypointsPatrol,
        };

        if (comp.BaseGoal == null)
        {
            if (now < comp.BaseWaitUntil)
            {
                comp.MoveDir = Vector2.Zero;
                MaybeBaseStaffChatter(uid, comp, now);
                return;
            }

            comp.BaseGoal = _random.Pick(waypoints);
        }

        // Convert stored grid-local waypoint into exact current world coordinates!
        var goalWorld = _transform.ToMapCoordinates(new EntityCoordinates(gridUid, comp.BaseGoal.Value)).Position;
        var dist = (goalWorld - pos).Length();
        if (dist <= 1.0f)
        {
            comp.BaseGoal = null;
            comp.BaseWaitUntil = now + TimeSpan.FromSeconds(_random.NextFloat(4.5f, 10.5f));
            comp.MoveDir = Vector2.Zero;
            MaybeBaseStaffChatter(uid, comp, now);
            return;
        }

        var sep = GetSeparation(uid, comp, pos, map);
        Steer(uid, comp, pos, goalWorld, sep, map, now);
        if (comp.MoveDir != Vector2.Zero)
            _transform.SetWorldRotation(uid, comp.MoveDir.ToWorldAngle());

        CheckStuck(uid, comp, pos, map, now);
        if (comp.StuckCount >= 4)
        {
            comp.StuckCount = 0;
            comp.BaseGoal = _random.Pick(waypoints);
        }
    }

    private void MaybeBaseStaffChatter(EntityUid uid, MarineComponent comp, TimeSpan now)
    {
        if (now < comp.NextBaseChatter)
            return;

        comp.NextBaseChatter = now + TimeSpan.FromSeconds(_random.NextFloat(26f, 52f));
        if (!_random.Prob(0.35f))
            return;

        var lines = comp.BaseStaffRole switch
        {
            "supply" => BaseChatterSupply,
            "medbay" => BaseChatterMedbay,
            "engineering" => BaseChatterEngineering,
            "command" => BaseChatterCommand,
            _ => BaseChatterPatrol,
        };

        _chat.TrySendInGameICMessage(uid, _random.Pick(lines), InGameICChatType.Speak, hideChat: false);
    }

    private void ThinkScripted(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        if (comp.ScriptGoal is { } goal && (goal - pos).Length() > 0.9f)
        {
            comp.Running = false;
            Steer(uid, comp, pos, goal, Vector2.Zero, map, now);

            if (comp.MoveDir != Vector2.Zero)
                _transform.SetWorldRotation(uid, comp.MoveDir.ToWorldAngle());
        }
        else
        {
            comp.MoveDir = Vector2.Zero;
        }

        CheckStuck(uid, comp, pos, map, now);
    }

    private void ThinkCivilian(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        comp.Home ??= pos;

        if (comp.StandUpAt != TimeSpan.Zero)
        {
            comp.MoveDir = Vector2.Zero;

            if (now >= comp.StandUpAt)
            {
                comp.StandUpAt = TimeSpan.Zero;
                _standing.Stand(uid);
            }

            return;
        }

        if (comp.Frozen || comp.Static)
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        comp.Fear = MathF.Max(0f, comp.Fear - 0.0005f);
        comp.Hunger = MathF.Min(1f, comp.Hunger + 0.00018f);
        comp.Thirst = MathF.Min(1f, comp.Thirst + 0.00014f);

        var sep = GetSeparation(uid, comp, pos, map);

        var hasNearbyShot = _director.TryGetNearestAnyShot(pos, map, 35f, 8f, now, out var shotEvent);
        var shotAge = hasNearbyShot ? now - shotEvent.Time : TimeSpan.MaxValue;
        var shotDist = hasNearbyShot ? (shotEvent.Position - pos).Length() : float.MaxValue;
        var combatNearby = shotAge < TimeSpan.FromSeconds(8) && shotDist < 10f;

        if (comp.Scene == null && shotAge < TimeSpan.FromSeconds(3) && shotDist < 18f && now >= comp.PanicUntil)
        {
            comp.Fear = MathF.Min(1f, comp.Fear + 0.15f);
            comp.PanicUntil = now + TimeSpan.FromSeconds(8f + 8f * comp.Fear);
            comp.PanicFrom = shotEvent.Position;
            GunReaction(uid, comp, now);
        }
        else if (comp.Scene == null && shotAge < TimeSpan.FromSeconds(1.5) && shotDist >= 18f && shotDist < 35f
                 && now >= comp.NextFlinch)
        {
            comp.NextFlinch = now + TimeSpan.FromSeconds(25);
            comp.ListenUntil = now + TimeSpan.FromSeconds(1.5);
            comp.Fear = MathF.Min(1f, comp.Fear + 0.05f);
            FacePoint(uid, shotEvent.Position);
            _chat.TrySendInGameICMessage(uid, "вздрагивает и прислушивается", InGameICChatType.Emote, false);
        }

        // Civilians also flee immediate battlefield hazards (grenades, rockets, reactor meltdown!)
        if (comp.Scene == null && _director.TryGetImmediateHazard(pos, map, out var hazard))
        {
            comp.Fear = MathF.Min(1f, comp.Fear + 0.35f);
            comp.PanicUntil = now + TimeSpan.FromSeconds(10);
            comp.PanicFrom = hazard.Position;
        }

        if (now < comp.ListenUntil && comp.Scene == null)
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        if (now >= comp.NextAwareness)
        {
            comp.NextAwareness = now + TimeSpan.FromSeconds(0.5);
            ScanSurroundings(uid, comp, pos, map, now);
        }

        if (comp.CivMode == MarineCivilianMode.Busy && comp.Scene == null && !comp.Partisan
            && (combatNearby || now < comp.PanicUntil))
        {
            comp.CivMode = MarineCivilianMode.Idle;
            comp.ScriptGoal = null;
        }

        if (comp.ScriptGoal is { } scripted)
        {
            if ((scripted - pos).Length() > 0.8f)
            {
                Steer(uid, comp, pos, scripted, sep, map, now);

                if (comp.MoveDir != Vector2.Zero)
                    _transform.SetWorldRotation(uid, comp.MoveDir.ToWorldAngle());
            }
            else
            {
                comp.MoveDir = Vector2.Zero;
            }

            CheckStuck(uid, comp, pos, map, now);
            return;
        }

        if (comp.CivMode == MarineCivilianMode.Busy)
        {
            comp.MoveDir = Vector2.Zero;
            return;
        }

        if (combatNearby || now < comp.PanicUntil)
        {
            EndCivilianActivity(uid, comp);

            if (now < comp.PanicUntil)
            {
                comp.Running = true;
                var away = pos - comp.PanicFrom;
                var goal = pos + (away.LengthSquared() > 0.01f ? Vector2.Normalize(away) : new Vector2(1f, 0f)) * 10f;
                Steer(uid, comp, pos, goal, sep, map, now);
                if (comp.MoveDir != Vector2.Zero)
                    _transform.SetWorldRotation(uid, comp.MoveDir.ToWorldAngle());
            }
            else
            {
                comp.MoveDir = Vector2.Zero;
            }

            CheckStuck(uid, comp, pos, map, now);
            return;
        }

        if (comp.PoliceNear && comp.Boldness < 0.7f && comp.CivMode is MarineCivilianMode.Meeting or MarineCivilianMode.Talking)
        {
            if (now >= comp.NextSilence)
            {
                comp.NextSilence = now + TimeSpan.FromSeconds(20);
                _chat.TrySendInGameICMessage(uid, "резко замолкает и отводит взгляд", InGameICChatType.Emote, false);
            }

            EndCivilianActivity(uid, comp);
        }

        comp.Running = false;
        Vector2? target = null;
        var useSeparation = true;

        switch (comp.CivMode)
        {
            case MarineCivilianMode.Meeting:
                target = ThinkMeeting(uid, comp, pos, now);
                useSeparation = false;
                break;

            case MarineCivilianMode.Talking:
                ThinkTalking(uid, comp, pos, now);
                useSeparation = false;
                break;

            case MarineCivilianMode.Route:
                target = ThinkRoute(uid, comp, pos, now);
                break;

            default:
                target = ThinkIdleCivilian(uid, comp, pos, map, now);
                break;
        }

        if (target is { } t)
            Steer(uid, comp, pos, t, useSeparation ? sep : Vector2.Zero, map, now);
        else
            comp.MoveDir = Vector2.Zero;

        if (comp.MoveDir != Vector2.Zero)
            _transform.SetWorldRotation(uid, comp.MoveDir.ToWorldAngle());

        CheckStuck(uid, comp, pos, map, now);
    }

    private void GunReaction(EntityUid uid, MarineComponent comp, TimeSpan now)
    {
        _life.PanicDrop(uid);

        if (now < comp.NextVoice || !_random.Prob(0.7f))
            return;

        comp.NextVoice = now + TimeSpan.FromSeconds(6);
        _chat.TrySendInGameICMessage(uid, _random.Pick(GunPhrases), InGameICChatType.Speak, false);
    }

    private void OnExplosiveGone(Entity<ExplosiveComponent> ent, ref EntityTerminatingEvent args)
    {
        if (!ent.Comp.Exploded)
            return;

        var xform = Transform(ent);
        if (xform.MapID == MapId.Nullspace)
            return;

        var pos = _transform.GetWorldPosition(xform);
        var map = xform.MapID;
        var now = _timing.CurTime;
        _director.RecordAcoustic(pos, map, "explosion", loudness: 42f, isExplosion: true, now);
        _director.TriggerBlastShockwave(pos, map, maxRadius: 13.5f, kickStrength: 0.36f, now);
        OnExplosion(pos, map);
    }

    public void OnExplosion(Vector2 pos, MapId map)
    {
        var now = _timing.CurTime;

        foreach (var (uid, comp) in _lookup.GetEntitiesInRange<MarineComponent>(new MapCoordinates(pos, map), 40f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (HasComp<ActorComponent>(uid) || _mobState.IsDead(uid))
                continue;

            var dist = (_transform.GetWorldPosition(uid) - pos).Length();

            // Military soldiers near an explosion become immediately combat-alert & hit cover!
            if (!comp.Passive)
            {
                comp.Alertness = 1f;
                if (dist < 28f && comp.Target == null && comp.HeardPoint == null)
                {
                    comp.HeardPoint = pos;
                    comp.HeardUntil = now + TimeSpan.FromSeconds(12);
                }

                if (dist < 10f && !comp.Static)
                {
                    comp.ThreatOrigin = pos;
                    comp.ThreatOriginTime = now;
                    EnterProne(uid, comp, now, 1.5f);
                }

                continue;
            }

            if (comp.Static || comp.Scene != null)
                continue;

            _life.PanicDrop(uid);

            if (comp.CivMode == MarineCivilianMode.Busy)
                comp.CivMode = MarineCivilianMode.Idle;

            comp.ScriptGoal = null;
            comp.Fear = MathF.Min(1f, comp.Fear + (dist < 14f ? 0.6f : 0.3f));
            comp.PanicUntil = now + TimeSpan.FromSeconds(14);
            comp.PanicFrom = pos;

            if (dist < 14f)
            {
                comp.StandUpAt = now + TimeSpan.FromSeconds(2);
                _standing.Down(uid, false, false);
            }

            if (now < comp.NextVoice)
                continue;

            comp.NextVoice = now + TimeSpan.FromSeconds(6);
            _chat.TrySendInGameICMessage(uid, _random.Pick(dist < 14f ? BlastNearPhrases : BlastFarPhrases), InGameICChatType.Speak, false);
        }
    }

    private void ScanSurroundings(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        comp.PoliceNear = false;
        var coords = new MapCoordinates(pos, map);
        var flags = LookupFlags.Dynamic | LookupFlags.Uncontained;

        foreach (var (other, otherComp) in _lookup.GetEntitiesInRange<MarineComponent>(coords, 6f, flags))
        {
            if (otherComp.Team != "north" || otherComp.Passive || _mobState.IsDead(other))
                continue;

            var otherPos = _transform.GetWorldPosition(other);
            if (!HasLineTo(uid, map, pos, otherPos))
                continue;

            comp.PoliceNear = true;
            comp.PoliceFrom = otherPos;
            break;
        }

        if (comp.Scene != null)
            return;

        foreach (var (player, _) in _lookup.GetEntitiesInRange<ActorComponent>(coords, 9f, flags))
        {
            var playerPos = _transform.GetWorldPosition(player);
            if (player == uid || !_reaction.IsMarkedHostile(player) || !HasLineTo(uid, map, pos, playerPos))
                continue;

            if (now >= comp.PanicUntil)
            {
                comp.PanicUntil = now + TimeSpan.FromSeconds(6);
                comp.PanicFrom = playerPos;
            }

            break;
        }
    }

    private bool HasLineTo(EntityUid uid, MapId map, Vector2 from, Vector2 to)
    {
        var delta = to - from;
        var len = delta.Length();

        return len < 0.5f || !Cast(null, map, from, delta / len, len, ShotMask, uid, out _, out _);
    }

    public void Frighten(Vector2 pos, MapId map, float radius, float amount, EntityUid? exclude, bool dropDown)
    {
        var now = _timing.CurTime;
        var flags = LookupFlags.Dynamic | LookupFlags.Uncontained;

        foreach (var (uid, comp) in _lookup.GetEntitiesInRange<MarineComponent>(new MapCoordinates(pos, map), radius, flags))
        {
            if (!comp.Passive || comp.Static || uid == exclude || comp.Scene != null || HasComp<ActorComponent>(uid)
                || _mobState.IsDead(uid))
            {
                continue;
            }

            var civPos = _transform.GetWorldPosition(uid);
            if (!dropDown && !HasLineTo(uid, map, civPos, pos))
                continue;

            comp.Fear = MathF.Min(1f, comp.Fear + amount * (1f - comp.Boldness * 0.5f));

            if (dropDown)
            {
                if (comp.CivMode == MarineCivilianMode.Busy)
                    comp.CivMode = MarineCivilianMode.Idle;

                comp.ScriptGoal = null;
                comp.PanicUntil = now + TimeSpan.FromSeconds(10);
                comp.PanicFrom = pos;
                comp.StandUpAt = now + TimeSpan.FromSeconds(2);
                _standing.Down(uid, false, false);
                continue;
            }

            if (comp.Fear >= 0.5f && now >= comp.PanicUntil)
            {
                comp.PanicUntil = now + TimeSpan.FromSeconds(6);
                comp.PanicFrom = pos;
            }

            if (now >= comp.NextFlinch)
            {
                comp.NextFlinch = now + TimeSpan.FromSeconds(10);
                _chat.TrySendInGameICMessage(uid, "в ужасе отворачивается", InGameICChatType.Emote, false);
            }
        }
    }

    private void EndCivilianActivity(EntityUid uid, MarineComponent comp)
    {
        if (comp.Partner is { } partner && TryComp<MarineComponent>(partner, out var other) && other.Partner == uid)
        {
            other.Partner = null;
            other.CivMode = MarineCivilianMode.Idle;
            other.Arrived = false;
        }

        comp.Partner = null;
        comp.CivMode = MarineCivilianMode.Idle;
        comp.Arrived = false;
        comp.RoutePoints = null;
    }

    private Vector2? ThinkIdleCivilian(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        if (comp.PoliceNear && comp.Boldness < 0.7f)
        {
            var away = pos - comp.PoliceFrom;
            var dir = away.LengthSquared() > 0.01f ? Vector2.Normalize(away) : new Vector2(1f, 0f);
            return pos + dir * 3f;
        }

        if (now >= comp.NextActivity)
        {
            comp.NextActivity = now + TimeSpan.FromSeconds(_random.NextFloat(15f, 35f));
            var roll = _random.NextFloat();
            var scared = comp.Fear >= 0.5f;

            if (!scared && roll < 0.45f && TryStartConversation(uid, comp, pos, map, now))
                return null;

            if (!scared && roll < 0.7f && TryStartRoute(comp, pos, now))
                return null;

            comp.RoamPoint = PickRoamPoint(uid, comp, pos, map);
            comp.NextRoam = now + TimeSpan.FromSeconds(_random.NextFloat(8f, 16f));
        }

        if (comp.RoamPoint is { } point && (point - pos).Length() > 1.2f)
            return point;

        return null;
    }

    private Vector2 PickRoamPoint(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map)
    {
        var home = comp.Home ?? pos;
        var scared = comp.Fear >= 0.5f;
        var spread = scared ? 6f : 10f;

        if (_random.Prob(scared ? 1f : 0.75f))
        {
            for (var i = 0; i < 12; i++)
            {
                var candidate = home + new Vector2(_random.NextFloat(-spread, spread), _random.NextFloat(-spread, spread));
                if (!IsRoofedAt(map, candidate))
                    continue;

                var delta = candidate - pos;
                var len = delta.Length();
                if (len < 1.5f || Cast(null, map, pos, delta / len, len, BlockMask, uid, out _, out _))
                    continue;

                return candidate;
            }
        }

        return home + new Vector2(_random.NextFloat(-8f, 8f), _random.NextFloat(-8f, 8f));
    }

    private bool IsRoofedAt(MapId map, Vector2 pos)
    {
        if (!_maps.TryFindGridAt(map, pos, out var gridUid, out var grid) || !TryComp<RoofComponent>(gridUid, out var roof))
            return false;

        var tile = _maps.WorldToTile(gridUid, grid, pos);
        return _roof.IsRooved((gridUid, grid, roof), tile);
    }

    private bool TryStartConversation(EntityUid uid, MarineComponent comp, Vector2 pos, MapId map, TimeSpan now)
    {
        var coords = new MapCoordinates(pos, map);
        var candidates = new List<(EntityUid Ent, MarineComponent Comp)>();

        foreach (var (other, otherComp) in _lookup.GetEntitiesInRange<MarineComponent>(coords, 12f, LookupFlags.Dynamic | LookupFlags.Uncontained))
        {
            if (other == uid || !otherComp.Passive || otherComp.Frozen || otherComp.Scene != null
                || otherComp.CivMode != MarineCivilianMode.Idle || now < otherComp.PanicUntil || _mobState.IsDead(other))
            {
                continue;
            }

            candidates.Add((other, otherComp));
        }

        if (candidates.Count == 0)
            return false;

        var (partner, partnerComp) = _random.Pick(candidates);
        var meet = FindMeetingPoint(uid, pos, map);
        var axis = Angle.FromDegrees(_random.NextFloat(0f, 360f)).ToWorldVec();

        comp.CivMode = MarineCivilianMode.Meeting;
        comp.Partner = partner;
        comp.MeetPoint = meet + axis * 0.7f;
        comp.Arrived = false;
        comp.Speaker = true;
        comp.MeetTimeout = now + TimeSpan.FromSeconds(25);

        partnerComp.CivMode = MarineCivilianMode.Meeting;
        partnerComp.Partner = uid;
        partnerComp.MeetPoint = meet - axis * 0.7f;
        partnerComp.Arrived = false;
        partnerComp.Speaker = false;
        partnerComp.MeetTimeout = now + TimeSpan.FromSeconds(25);
        return true;
    }

    private Vector2 FindMeetingPoint(EntityUid uid, Vector2 pos, MapId map)
    {
        var best = float.MaxValue;
        var found = false;
        var spot = pos;
        var points = EntityQueryEnumerator<MarineCivilianPointComponent, TransformComponent>();

        while (points.MoveNext(out _, out var point, out var xform))
        {
            if (!(point.Talk || point.Kind == MarinePointKind.Talk) || xform.MapID != map)
                continue;

            var p = _transform.GetWorldPosition(xform);
            var d = (p - pos).Length();

            if (d > 25f || d >= best)
                continue;

            var busy = false;
            foreach (var (_, other) in _lookup.GetEntitiesInRange<MarineComponent>(new MapCoordinates(p, map), 2f, LookupFlags.Dynamic | LookupFlags.Uncontained))
            {
                if (other.Passive && other.CivMode is MarineCivilianMode.Meeting or MarineCivilianMode.Talking)
                    busy = true;
            }

            if (busy)
                continue;

            best = d;
            spot = p;
            found = true;
        }

        if (found)
            return spot;

        for (var i = 0; i < 12; i++)
        {
            var candidate = pos + new Vector2(_random.NextFloat(-8f, 8f), _random.NextFloat(-8f, 8f));
            if (!IsRoofedAt(map, candidate))
                continue;

            var delta = candidate - pos;
            var len = delta.Length();
            if (len < 1.5f || Cast(null, map, pos, delta / len, len, BlockMask, uid, out _, out _))
                continue;

            return candidate;
        }

        return pos + new Vector2(_random.NextFloat(-2f, 2f), _random.NextFloat(-2f, 2f));
    }

    private Vector2? ThinkMeeting(EntityUid uid, MarineComponent comp, Vector2 pos, TimeSpan now)
    {
        if (comp.Partner is not { } partner || !TryComp<MarineComponent>(partner, out var other)
            || other.Partner != uid || _mobState.IsDead(partner) || now >= comp.MeetTimeout)
        {
            EndCivilianActivity(uid, comp);
            return null;
        }

        if ((comp.MeetPoint - pos).Length() > 0.5f)
        {
            comp.Arrived = false;
            return comp.MeetPoint;
        }

        comp.Arrived = true;
        FacePoint(uid, _transform.GetWorldPosition(partner));

        if (comp.Speaker && other.Arrived)
        {
            var until = now + TimeSpan.FromSeconds(_random.NextFloat(50f, 70f));
            comp.CivMode = MarineCivilianMode.Talking;
            comp.TalkUntil = until;
            comp.NextEmote = now + TimeSpan.FromSeconds(2);
            other.CivMode = MarineCivilianMode.Talking;
            other.TalkUntil = until;
            other.NextEmote = comp.NextEmote;
        }

        return null;
    }

    private void ThinkTalking(EntityUid uid, MarineComponent comp, Vector2 pos, TimeSpan now)
    {
        if (comp.Partner is not { } partner || !TryComp<MarineComponent>(partner, out var other)
            || other.Partner != uid || _mobState.IsDead(partner))
        {
            EndCivilianActivity(uid, comp);
            return;
        }

        var partnerPos = _transform.GetWorldPosition(partner);
        FacePoint(uid, partnerPos);

        if (now >= comp.TalkUntil)
        {
            if (comp.Fear > 0.3f)
                other.Fear = MathF.Min(1f, other.Fear + 0.08f);

            if (other.Fear > 0.3f)
                comp.Fear = MathF.Min(1f, comp.Fear + 0.08f);

            var away = pos - partnerPos;
            var dir = away.LengthSquared() > 0.01f ? Vector2.Normalize(away) : new Vector2(1f, 0f);

            EndCivilianActivity(uid, comp);
            comp.NextActivity = now + TimeSpan.FromSeconds(_random.NextFloat(20f, 40f));
            comp.RoamPoint = pos + dir * 6f;
            comp.NextRoam = now + TimeSpan.FromSeconds(8);
            return;
        }

        if (!comp.Speaker || now < comp.NextEmote)
            return;

        _chat.TrySendInGameICMessage(uid, _random.Pick(TalkEmotes), InGameICChatType.Emote, false);
        comp.Speaker = false;
        other.Speaker = true;
        comp.NextEmote = now + TimeSpan.FromSeconds(10);
        other.NextEmote = comp.NextEmote;
    }

    private bool TryStartRoute(MarineComponent comp, Vector2 pos, TimeSpan now)
    {
        var routes = new Dictionary<string, List<(int Order, Vector2 Pos)>>();
        var points = EntityQueryEnumerator<MarineCivilianPointComponent, TransformComponent>();

        while (points.MoveNext(out _, out var point, out var xform))
        {
            if (point.Talk || point.Kind != MarinePointKind.Walk)
                continue;

            if (comp.Route.Length > 0 && point.Route != comp.Route)
                continue;

            var p = _transform.GetWorldPosition(xform);
            if ((p - pos).Length() > 60f)
                continue;

            if (!routes.TryGetValue(point.Route, out var list))
            {
                list = new List<(int, Vector2)>();
                routes[point.Route] = list;
            }

            list.Add((point.Order, p));
        }

        if (routes.Count == 0)
            return false;

        var chosen = _random.Pick(new List<List<(int Order, Vector2 Pos)>>(routes.Values));
        if (chosen.Count < 2)
            return false;

        chosen.Sort((a, b) => a.Order.CompareTo(b.Order));

        var nearest = 0;
        var bestDist = float.MaxValue;
        for (var i = 0; i < chosen.Count; i++)
        {
            var d = (chosen[i].Pos - pos).Length();
            if (d < bestDist)
            {
                bestDist = d;
                nearest = i;
            }
        }

        comp.RoutePoints = chosen.ConvertAll(x => x.Pos);
        comp.RouteIndex = nearest;
        comp.CivMode = MarineCivilianMode.Route;
        return true;
    }

    private Vector2? ThinkRoute(EntityUid uid, MarineComponent comp, Vector2 pos, TimeSpan now)
    {
        if (comp.RoutePoints == null || comp.RouteIndex >= comp.RoutePoints.Count)
        {
            comp.RoutePoints = null;
            comp.CivMode = MarineCivilianMode.Idle;
            comp.NextActivity = now + TimeSpan.FromSeconds(_random.NextFloat(10f, 20f));
            return null;
        }

        var goal = comp.RoutePoints[comp.RouteIndex];
        if ((goal - pos).Length() < 1.5f)
        {
            comp.RouteIndex++;
            return null;
        }

        return goal;
    }

    private void FacePoint(EntityUid uid, Vector2 point)
    {
        var delta = point - _transform.GetWorldPosition(uid);
        if (delta.LengthSquared() > 0.01f)
            _transform.SetWorldRotation(uid, delta.ToWorldAngle());
    }
}

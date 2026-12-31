using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// A body going down: joints that fall, held apart by bones and stopped by the floor and walls. Only for drawing, nobody can hit it.
/// </summary>
public sealed class Ragdoll
{
    const int Head = 0, ShoulderR = 1, ElbowR = 2, WristR = 3, ShoulderL = 4, ElbowL = 5, WristL = 6, HipR = 7, KneeR = 8, AnkleR = 9, HipL = 10, KneeL = 11, AnkleL = 12, Joints = 13;
    const float Step = 1 / 120f, Settled = 4;
    static readonly float[] Thick = [0.11f, 0.12f, 0.055f, 0.05f, 0.12f, 0.055f, 0.05f, 0.125f, 0.08f, 0.06f, 0.125f, 0.08f, 0.06f];

    // Which joints a bone holds apart, by how much, and whether it only keeps them from coming closer.
    readonly List<(int A, int B, float From, float Full, bool Least)> _bones = [];
    readonly Vector3[] _at = new Vector3[Joints], _was = new Vector3[Joints];
    readonly float[] _floor = new float[Joints];
    readonly Basis[] _turns;
    readonly Transform3D[] _parts;
    float _time, _owed;

    /// <param name="push">How the last hit moves the upper body, in m/s.</param>
    public Ragdoll(Part[] parts, Vector3 velocity, Vector3 push, float twist)
    {
        _parts = [.. parts.Select(p => new Transform3D(new Basis(new Quaternion(p.Turn.X, p.Turn.Y, p.Turn.Z, p.Turn.W).Normalized()), p.Centre.G()))];
        _turns = [.. _parts.Select(p => p.Basis)];
        Vector3 End(int part, int way) => _parts[part].Origin + _parts[part].Basis.Y * (way * (parts[part].Half.Y - 0.02f));
        _at[Head] = _parts[0].Origin;
        for (int side = 0; side < 2; side++)
        {
            int arm = 4 + side * 3, leg = 10 + side * 3, s = side * 3;
            (_at[ShoulderR + s], _at[ElbowR + s], _at[WristR + s]) = (End(arm, 1), End(arm + 1, -1), End(arm + 2, -1));
            (_at[HipR + s], _at[KneeR + s], _at[AnkleR + s]) = (End(leg, 1), End(leg, -1), End(leg + 1, -1));
        }

        void Hold(int a, int b, float full, bool least = false) => _bones.Add((a, b, _at[a].DistanceTo(_at[b]), full, least));
        Hold(ShoulderR, ShoulderL, 0.43f);
        Hold(HipR, HipL, 0.19f);
        for (int s = 0; s <= 3; s += 3)
        {
            Hold(ShoulderR + s, HipR + s, 0.61f);
            Hold(ShoulderR + s, HipL - s, 0.67f);
            Hold(Head, ShoulderR + s, 0.3f);
            Hold(Head, HipR + s, 0.68f, true);
            Hold(ShoulderR + s, ElbowR + s, 0.28f);
            Hold(ElbowR + s, WristR + s, 0.28f);
            Hold(ShoulderR + s, WristR + s, 0.2f, true);
            Hold(WristR + s, HipR + s, 0.14f, true);
            Hold(WristR + s, HipL - s, 0.14f, true);
            Hold(ElbowR + s, HipL - s, 0.26f, true);
            Hold(WristR + s, ShoulderL - s, 0.2f, true);
            Hold(WristR + s, Head, 0.17f, true);
            Hold(HipR + s, KneeR + s, 0.394f);
            Hold(KneeR + s, AnkleR + s, 0.394f);
            Hold(HipR + s, AnkleR + s, 0.27f, true);
            Hold(ShoulderR + s, KneeR + s, 0.42f, true);
        }
        Hold(KneeR, KneeL, 0.15f, true);
        Hold(AnkleR, AnkleL, 0.13f, true);
        Hold(WristR, WristL, 0.1f, true);

        // The hit moves the chest and head, and the knees give way, one before the other.
        var ahead = -_parts[1].Basis.Z;
        for (int i = 0; i < Joints; i++)
        {
            var v = velocity * 0.85f + push * (i is Head or ShoulderR or ShoulderL ? 1 : i is HipR or HipL ? 0.45f : 0.3f);
            if (i is KneeR or KneeL) v += ahead * (i == KneeR == twist > 0 ? 1.6f : 0.7f);
            if (i is ShoulderR or ShoulderL) v += ahead * (twist * (i == ShoulderR ? 0.7f : -0.7f));
            _was[i] = _at[i] - v * Step;
            _floor[i] = _parts[12].Origin.Y - 0.05f;
        }
    }

    public Transform3D[] Fall(float dt, PhysicsDirectSpaceState3D? space)
    {
        if (_time > Settled) return _parts;
        _owed = Mathf.Min(_owed + dt, 0.1f);
        if (space is not null) Feel(space);
        for (; _owed >= Step; _owed -= Step) Move();
        Pose();
        return _parts;
    }

    /// <summary>Finds the ground under every joint, and keeps limbs from reaching through walls.</summary>
    void Feel(PhysicsDirectSpaceState3D space)
    {
        var middle = (_at[HipR] + _at[HipL] + _at[ShoulderR] + _at[ShoulderL]) / 4;
        for (int i = 0; i < Joints; i++)
        {
            var out_ = _at[i] - middle;
            using var wall = Look(space, middle, _at[i] + out_.Normalized() * Thick[i]);
            if (wall.Count > 0 && wall["normal"].AsVector3() is { Y: < 0.5f } facing)
            {
                var deep = Thick[i] - (_at[i] - wall["position"].AsVector3()).Dot(facing);
                if (deep > 0) { _at[i] += facing * deep; _was[i] += facing * deep; }
            }
            using var ground = Look(space, _at[i] + Vector3.Up * 0.2f, _at[i] + Vector3.Down * 3);
            if (ground.Count > 0) _floor[i] = ground["position"].AsVector3().Y;
        }
    }

    public static Godot.Collections.Dictionary Look(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to)
    {
        using var query = PhysicsRayQueryParameters3D.Create(from, to, 1);
        return space.IntersectRay(query);
    }

    void Move()
    {
        _time += Step;
        for (int i = 0; i < Joints; i++)
        {
            var going = (_at[i] - _was[i]) * 0.995f;
            // Nothing slides far once it is down.
            if (_at[i].Y < _floor[i] + Thick[i] + 0.004f) going *= new Vector3(0.8f, 0.3f, 0.8f);
            _was[i] = _at[i];
            _at[i] += going + Vector3.Down * (9.8f * Step * Step);
        }
        float grown = Mathf.Min(1, _time / 0.4f);
        for (int round = 0; round < 6; round++)
        {
            foreach (var (a, b, from, full, least) in _bones)
            {
                var apart = _at[b] - _at[a];
                float far = Mathf.Max(apart.Length(), 0.001f), want = least ? Mathf.Lerp(Mathf.Min(from, full), full, grown) : Mathf.Lerp(from, full, grown);
                if (least && far >= want) continue;
                // The trunk is heavier than what hangs off it.
                float weightA = Heavy(a) ? 0.35f : 1, weightB = Heavy(b) ? 0.35f : 1;
                var fix = apart * ((far - want) / far / (weightA + weightB));
                _at[a] += fix * weightA;
                _at[b] -= fix * weightB;
            }
            var body = Trunk();
            for (int s = 0; s <= 3; s += 3)
            {
                // Knees only bend one way, and thighs do not swing far behind.
                var bend = (_at[KneeR + s] - (_at[HipR + s] + _at[AnkleR + s]) / 2).Dot(-body.Z);
                if (bend < 0.01f) { _at[KneeR + s] -= body.Z * ((0.01f - bend) * 0.5f); _at[AnkleR + s] += body.Z * ((0.01f - bend) * 0.5f); }
                var behind = (_at[KneeR + s] - _at[HipR + s]).Dot(body.Z) - 0.12f;
                if (behind > 0) { _at[KneeR + s] -= body.Z * (behind * 0.6f); _at[HipR + s] += body.Z * (behind * 0.2f); }
            }
            for (int i = 0; i < Joints; i++) _at[i].Y = Mathf.Max(_at[i].Y, _floor[i] + Thick[i]);
        }
    }

    static bool Heavy(int joint) => joint is ShoulderR or ShoulderL or HipR or HipL;

    Basis Trunk()
    {
        var up = (_at[ShoulderR] + _at[ShoulderL] - _at[HipR] - _at[HipL]).Normalized();
        var back = (_at[ShoulderR] - _at[ShoulderL] + _at[HipR] - _at[HipL]).Cross(up).Normalized();
        return new(up.Cross(back), up, back);
    }

    void Pose()
    {
        var body = Trunk();
        Vector3 top = (_at[ShoulderR] + _at[ShoulderL]) / 2, low = (_at[HipR] + _at[HipL]) / 2;
        // Eases out of the pose the body died in.
        float ease = 1 - Mathf.Exp(-_time * 9);
        void Trunked(int part, float down) => _parts[part] = new(Turn(part, body, ease), top.Lerp(low, down));
        Trunked(1, 0.176f);
        Trunked(2, 0.735f);
        Trunked(3, 1.088f);
        var up = (_at[Head] - top).Normalized();
        var back = body.X.Cross(up).Normalized();
        _parts[0] = new(Turn(0, new(up.Cross(back), up, back), ease), _at[Head]);
        for (int side = 0; side < 2; side++)
        {
            int arm = 4 + side * 3, leg = 10 + side * 3, s = side * 3;
            Vector3 shoulder = _at[ShoulderR + s], elbow = _at[ElbowR + s], cap = shoulder.Lerp(elbow, 0.42f);
            Bone(arm, shoulder, cap);
            Bone(arm + 1, cap, elbow);
            Bone(arm + 2, elbow, _at[WristR + s]);
            Bone(leg, _at[HipR + s], _at[KneeR + s]);
            Bone(leg + 1, _at[KneeR + s], _at[AnkleR + s]);
            // Feet hang loose, and lie flat rather than dig in.
            var shin = _parts[leg + 1].Basis;
            var ankle = _at[AnkleR + s];
            var toe = (-shin.Z - shin.Y * 0.55f).Normalized();
            float room = (_floor[AnkleR + s] + 0.05f - ankle.Y) / 0.17f;
            if (toe.Y < room) toe = ((toe - shin.Y * 0.4f) with { Y = 0 }).Normalized() + Vector3.Up * room;
            toe = toe.Normalized();
            var across = toe.Cross(shin.Y + shin.Z * 0.3f).Normalized();
            var foot = Turn(leg + 2, new(across, across.Cross(toe) * 1, -toe), ease);
            _parts[leg + 2] = new(foot, ankle + foot * new Vector3(0, -0.005f, -0.045f));
        }
    }

    Basis Turn(int part, Basis to, float ease) => ease > 0.99f ? to : new(_turns[part].GetRotationQuaternion().Slerp(to.Orthonormalized().GetRotationQuaternion(), ease));

    /// <summary>Swings a bone the shortest way to its new line, so it never flips round.</summary>
    void Bone(int part, Vector3 from, Vector3 to)
    {
        Vector3 was = _parts[part].Basis.Y, now = (from - to).Normalized();
        var turn = was.Dot(now) < 0.99999f ? new Basis(new Quaternion(was, now)) * _parts[part].Basis : _parts[part].Basis;
        _parts[part] = new(turn.Orthonormalized(), (from + to) / 2);
    }
}

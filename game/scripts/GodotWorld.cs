using Godot;
using Resurgency.Sim;
using Num = System.Numerics;

namespace Resurgency.Game;

public static class Convert
{
    public static Vector3 G(this Num.Vector3 v) => new(v.X, v.Y, v.Z);
    public static Num.Vector3 N(this Vector3 v) => new(v.X, v.Y, v.Z);
}

/// <summary>Answers the simulation's collision questions with Godot physics.</summary>
public sealed class GodotWorld : IWorld, IDisposable
{
    const float Gap = 0.01f;
    readonly World3D _world;
    readonly Rid _body;
    readonly BoxShape3D _shape = new(), _probe = new();
    readonly PhysicsTestMotionParameters3D _motion = new() { Margin = 0.001f, MaxCollisions = 4 };
    readonly PhysicsTestMotionResult3D _result = new();

    /// <summary>What the last successful ray hit.</summary>
    public Node? LastRayNode { get; private set; }

    public GodotWorld(World3D world)
    {
        _world = world;
        _body = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(_body, PhysicsServer3D.BodyMode.Kinematic);
        PhysicsServer3D.BodyAddShape(_body, _shape.GetRid());
        PhysicsServer3D.BodySetCollisionLayer(_body, 0);
        PhysicsServer3D.BodySetCollisionMask(_body, 1);
        PhysicsServer3D.BodySetSpace(_body, world.Space);
    }

    static Transform3D Centre(Num.Vector3 feet, float height) => new(Basis.Identity, feet.G() + new Vector3(0, height / 2, 0));

    public Sweep SweepBox(Num.Vector3 feet, float halfWidth, float height, Num.Vector3 motion)
    {
        var size = new Vector3(halfWidth * 2, height, halfWidth * 2);
        if (_shape.Size != size) _shape.Size = size;
        _motion.From = Centre(feet, height);
        _motion.Motion = motion.G();
        if (!PhysicsServer3D.BodyTestMotion(_body, _motion, _result)) return new(motion, false, default);
        // Of everything touched, the surface facing the motion most squarely is the one that stopped it.
        int best = 0;
        for (int i = 1; i < _result.GetCollisionCount(); i++)
            if (_result.GetCollisionNormal(i).Dot(_motion.Motion) < _result.GetCollisionNormal(best).Dot(_motion.Motion)) best = i;
        var normal = _result.GetCollisionNormal(best);
        if (motion.Y < 0 && motion.X == 0 && motion.Z == 0 && normal.Y < 0.99f) normal = FaceUnder(_result.GetCollisionPoint(best), normal);
        return new(_result.GetTravel().N(), true, normal.N());
    }

    /// <summary>
    /// Jolt rounds box edges slightly, so resting on the lip of a step reports a slanted surface.
    /// Look straight down just inside the contact to get the real one.
    /// </summary>
    Vector3 FaceUnder(Vector3 point, Vector3 normal)
    {
        var inward = new Vector3(-normal.X, 0, -normal.Z).Normalized() * 0.02f;
        var from = point + inward + Vector3.Up * 0.1f;
        using var hit = Cast(from, from + Vector3.Down * 0.2f, []);
        return hit.Count > 0 && hit["normal"].AsVector3().Y > normal.Y ? hit["normal"].AsVector3() : normal;
    }

    public bool Fits(Num.Vector3 feet, float halfWidth, float height)
    {
        _probe.Size = new Vector3(halfWidth * 2 - Gap, height - Gap, halfWidth * 2 - Gap);
        using var query = new PhysicsShapeQueryParameters3D { Shape = _probe, Transform = Centre(feet, height), CollisionMask = 1 };
        return _world.DirectSpaceState.IntersectShape(query, 1).Count == 0;
    }

    const float DeepestLook = 2;

    public RayHit Ray(Num.Vector3 from, Num.Vector3 to)
    {
        using var hit = Cast(from.G(), to.G(), []);
        if (hit.Count == 0) return default;
        var node = LastRayNode = hit["collider"].As<Node>();
        var material = node.HasMeta("material") ? node.GetMeta("material").AsString() : "";
        var point = hit["position"].AsVector3();
        return new(true, point.N(), hit["normal"].AsVector3().N(), material,
            material == "" ? float.PositiveInfinity : Thickness(point, (to - from).G().Normalized(), hit["rid"].AsRid()));
    }

    Godot.Collections.Dictionary Cast(Vector3 from, Vector3 to, Godot.Collections.Array<Rid> skip)
    {
        // Thousands of these are made a minute. Letting go of them at once keeps the engine from tripping over the leftovers when the game closes.
        using var query = PhysicsRayQueryParameters3D.Create(from, to, 1, skip);
        return _world.DirectSpaceState.IntersectRay(query);
    }

    /// <summary>Looks back from beyond the surface to find where the same object ends.</summary>
    float Thickness(Vector3 point, Vector3 along, Rid target)
    {
        var skip = new Godot.Collections.Array<Rid>();
        for (int i = 0; i < 8; i++)
        {
            using var back = Cast(point + along * DeepestLook, point, skip);
            if (back.Count == 0) break;
            if (back["rid"].AsRid() == target) return point.DistanceTo(back["position"].AsVector3());
            skip.Add(back["rid"].AsRid());
        }
        return float.PositiveInfinity;
    }

    public void Dispose() => PhysicsServer3D.FreeRid(_body);
}

using Godot;

namespace ProjectActuate;

// Keeps engine objects and collision details on the simulation side of the sensor boundary.
internal sealed class ArenaSensorSources(RigidBody3D robot, StaticBody3D floor, IMotorHardware motors)
{
    internal const string LeftEncoderId = "encoder.left";
    internal const string RightEncoderId = "encoder.right";

    private readonly Rid _floor = floor.GetRid();
    private readonly PhysicsRayQueryParameters3D _rangeQuery = new()
    {
        Exclude = new Godot.Collections.Array<Rid> { robot.GetRid() },
        HitFromInside = true,
    };

    internal double ReadShaft(string id) => id switch
    {
        LeftEncoderId => motors.Left.ShaftRotation,
        RightEncoderId => motors.Right.ShaftRotation,
        _ => throw new System.ArgumentException($"No shaft is wired to {id}.", nameof(id)),
    };

    internal double ReadLocalYawRate() => robot.AngularVelocity.Dot(robot.GlobalBasis.Y.Normalized());

    internal double? ReadDistance(DistanceConfiguration configuration)
    {
        Transform3D transform = robot.GlobalTransform;
        Vector3 position = transform * ToGodot(configuration.Position);
        Vector3 direction = (transform.Basis * LocalDirection(configuration)).Normalized();
        _rangeQuery.From = position;
        _rangeQuery.To = position + direction * (float)configuration.Range;
        var hit = robot.GetWorld3D().DirectSpaceState.IntersectRay(_rangeQuery);
        return hit.Count == 0 ? null : System.Math.Min(configuration.Range, position.DistanceTo(hit["position"].AsVector3()));
    }

    internal bool ReadContact(ContactConfiguration configuration)
    {
        var state = PhysicsServer3D.BodyGetDirectState(robot.GetRid());
        if (state is null)
        {
            return false;
        }

        // Godot reports world-space points for contacts on this body. Transform them
        // into robot space for a spherical bumper region, excluding the support floor.
        var inverse = state.Transform.AffineInverse();
        var center = ToGodot(configuration.Position);
        double radiusSquared = configuration.Radius * configuration.Radius;
        for (int index = 0; index < state.GetContactCount(); index++)
        {
            if (state.GetContactCollider(index) == _floor)
            {
                continue;
            }

            var point = inverse * state.GetContactLocalPosition(index);
            if (point.DistanceSquaredTo(center) <= radiusSquared)
            {
                return true;
            }
        }

        return false;
    }

    internal static Vector3 ToGodot(System.Numerics.Vector3 value) => new(value.X, value.Y, value.Z);

    internal static Vector3 LocalDirection(DistanceConfiguration configuration) =>
        ToGodot(System.Numerics.Vector3.Normalize(configuration.Direction));
}

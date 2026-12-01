using System;
using Godot;

namespace ProjectActuate;

/// <summary>Applies the two virtual wheel contacts to a single rigid chassis.</summary>
public sealed class DifferentialDrive : IMotorHardware
{
    private const float LongitudinalStiffness = 180f; // N per m/s of relative wheel speed.
    private const float LateralStiffness = 110f;      // N per m/s of sideways speed.
    private const float RollingResistanceFadeSpeed = 0.25f; // m/s.

    private readonly MotorDriver _left = new();
    private readonly MotorDriver _right = new();
    private readonly float _gravity = ProjectSettings.GetSetting("physics/3d/default_gravity").AsSingle();

    public MotorState Left => _left.State;
    public MotorState Right => _right.State;
    public WheelDiagnostics LeftDiagnostics => _left.Diagnostics;
    public WheelDiagnostics RightDiagnostics => _right.Diagnostics;

    public void SetMotorPowers(float left, float right)
    {
        _left.SetPower(left);
        _right.SetPower(right);
    }

    public void Reset()
    {
        _left.Reset();
        _right.Reset();
    }

    public void Step(RigidBody3D body, DriveParameters parameters, float delta, bool grounded)
    {
        if (!grounded)
        {
            _left.Step(parameters, delta, default);
            _right.Step(parameters, delta, default);
            return;
        }

        Vector3 forward = -body.GlobalBasis.Z;
        Vector3 right = body.GlobalBasis.X;
        float halfTrack = parameters.WheelSpacing * 0.5f;
        float wheelLoad = body.Mass * _gravity * 0.5f;
        float longitudinalLimit = wheelLoad * parameters.LongitudinalTraction;
        float lateralLimit = wheelLoad * parameters.LateralTraction;

        // Soften the contact for one tick of expected chassis acceleration. The
        // estimate covers straight thrust and yaw from opposing wheel forces.
        float translationResponse = 2f / body.Mass;
        Vector3 up = body.GlobalBasis.Y;
        float inverseYawInertia = up.Dot(body.GetInverseInertiaTensor() * up);
        float yawResponse = 2f * halfTrack * halfTrack * inverseYawInertia;
        float longitudinalStiffness = 1f / (1f / LongitudinalStiffness +
            delta * (translationResponse + yawResponse));
        float lateralStiffness = 1f / (1f / LateralStiffness + delta * translationResponse);

        ApplyWheel(_left, -right * halfTrack);
        ApplyWheel(_right, right * halfTrack);

        void ApplyWheel(MotorDriver driver, Vector3 offset)
        {
            Vector3 pointVelocity = body.LinearVelocity + body.AngularVelocity.Cross(offset);
            float groundSpeed = pointVelocity.Dot(forward);
            var contact = new WheelContact(
                parameters.WheelDiameter * 0.5f, groundSpeed, longitudinalStiffness, longitudinalLimit);
            float longitudinalForce = driver.Step(parameters, delta, contact);

            // Longitudinal traction takes priority when the combined request
            // exceeds an elliptical grip budget.
            float longitudinalUse = longitudinalLimit > 0f ? longitudinalForce / longitudinalLimit : 0f;
            float remainingLateral = lateralLimit * MathF.Sqrt(Math.Max(0f, 1f - longitudinalUse * longitudinalUse));
            float lateralForce = Math.Clamp(
                -pointVelocity.Dot(right) * lateralStiffness, -remainingLateral, remainingLateral);

            float rollingDrag = parameters.RollingResistance * wheelLoad *
                Math.Clamp(groundSpeed / RollingResistanceFadeSpeed, -1f, 1f);
            Vector3 force = forward * (longitudinalForce - rollingDrag) + right * lateralForce;
            if (!force.IsZeroApprox())
            {
                body.ApplyForce(force, offset);
            }
        }
    }
}


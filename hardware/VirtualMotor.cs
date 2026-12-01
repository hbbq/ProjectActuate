using System;

namespace ProjectActuate;

internal sealed class MotorDriver
{
    private readonly VirtualMotor _motor = new();
    private float _power;

    internal MotorState State => new(_power, _motor.AngularVelocity, _motor.ShaftRotation);
    internal WheelDiagnostics Diagnostics { get; private set; }

    internal void SetPower(float power)
    {
        _power = float.IsFinite(power) ? Math.Clamp(power, -1f, 1f) : 0f;
    }

    internal float Step(DriveParameters parameters, float delta, WheelContact contact)
    {
        (float force, WheelDiagnostics diagnostics) = _motor.Step(
            _power, parameters.MotorSpeed, parameters.MotorTorque, delta, contact);
        Diagnostics = diagnostics;
        return force;
    }

    internal void Reset()
    {
        _motor.Reset();
        _power = 0f;
        Diagnostics = default;
    }
}

internal readonly record struct WheelContact(
    float Radius, float GroundSpeed, float Stiffness, float ForceLimit)
{
    internal float SlipAt(float shaftSpeed) => Radius * shaftSpeed - GroundSpeed;

    internal float ForceAt(float shaftSpeed) =>
        Math.Clamp(Stiffness * SlipAt(shaftSpeed), -ForceLimit, ForceLimit);
}

/// <summary>A DC-like shaft model with a fixed equivalent inertia and a 1:1 wheel coupling.</summary>
internal sealed class VirtualMotor
{
    private const float ShaftInertia = 0.035f; // kg·m², including the equivalent wheel inertia.
    private const float SlipThreshold = 0.15f; // m/s of absolute slip under saturation.
    private const float StallSpeed = 0.65f;    // rad/s.

    internal float AngularVelocity { get; private set; }
    internal double ShaftRotation { get; private set; }

    internal (float Force, WheelDiagnostics Diagnostics) Step(
        float power, float maxSpeed, float maxTorque, float delta, WheelContact contact)
    {
        float previousSpeed = AngularVelocity;
        float inertiaPerStep = ShaftInertia / delta;
        float TorqueAt(float speed) => Math.Clamp(
            maxTorque * (power - speed / maxSpeed), -maxTorque, maxTorque);

        // A backward step keeps the stiff tire and motor feedback stable. The
        // force balance is monotonic, including at the torque and traction caps.
        float low = -maxSpeed;
        float high = maxSpeed;
        for (int iteration = 0; iteration < 20; iteration++)
        {
            float speed = (low + high) * 0.5f;
            float residual = inertiaPerStep * (speed - previousSpeed) -
                TorqueAt(speed) + contact.Radius * contact.ForceAt(speed);
            if (residual == 0f)
            {
                low = high = speed;
                break;
            }

            if (residual < 0f)
            {
                low = speed;
            }
            else
            {
                high = speed;
            }
        }

        AngularVelocity = (low + high) * 0.5f;
        ShaftRotation += 0.5 * (previousSpeed + AngularVelocity) * delta;

        float driveTorque = TorqueAt(AngularVelocity);
        float force = contact.ForceAt(AngularVelocity);
        float loadTorque = contact.Radius * Math.Abs(force);
        float slip = contact.SlipAt(AngularVelocity);
        bool slipping = Math.Abs(slip) >= SlipThreshold && Math.Abs(force) >= contact.ForceLimit * 0.98f;
        bool stalled = !slipping && Math.Abs(power) >= 0.2f &&
            Math.Abs(AngularVelocity) < StallSpeed && loadTorque > 0f &&
            loadTorque >= 0.8f * Math.Abs(power) * maxTorque;

        return (force, new WheelDiagnostics(loadTorque, slip, slipping, stalled, driveTorque));
    }

    internal void Reset()
    {
        AngularVelocity = 0f;
        ShaftRotation = 0;
    }
}


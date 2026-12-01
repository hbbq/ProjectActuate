namespace ProjectActuate;

/// <summary>The controller-facing interface to the two virtual motor drivers.</summary>
public interface IMotorHardware
{
    void SetMotorPowers(float left, float right);

    MotorState Left { get; }
    MotorState Right { get; }
}

/// <summary>Driver command (−1 to +1), shaft speed (rad/s), and signed shaft rotation (rad).</summary>
public readonly record struct MotorState(float Command, float AngularVelocity, double ShaftRotation);

/// <summary>Developer telemetry from virtual wheel and ground interaction.</summary>
public readonly record struct WheelDiagnostics(
    float LoadTorque,   // Magnitude of the road reaction on the shaft, N·m.
    float SlipSpeed,    // Signed rim speed minus local longitudinal ground speed, m/s.
    bool IsSlipping,
    bool IsStalled,
    float DriveTorque); // Signed torque produced by the motor, N·m.


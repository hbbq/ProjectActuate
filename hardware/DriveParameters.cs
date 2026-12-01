using System;

namespace ProjectActuate;

/// <summary>Configuration shared by the two motor and wheel assemblies.</summary>
public sealed record DriveParameters
{
    public static DriveParameters Default { get; } = new();

    public float MotorSpeed { get; init; } = 22f;          // No-load shaft speed at full power, rad/s.
    public float MotorTorque { get; init; } = 3f;          // Peak actuator torque, N·m.
    public float Mass { get; init; } = 2.8f;               // Chassis mass, kg.
    public float WheelDiameter { get; init; } = 0.36f;     // Metres.
    public float WheelSpacing { get; init; } = 1f;         // Track width, metres between contact points.
    public float LongitudinalTraction { get; init; } = 0.9f;
    public float LateralTraction { get; init; } = 1f;
    public float RollingResistance { get; init; } = 0.035f;

    internal void Validate()
    {
        RequirePositive(MotorSpeed, nameof(MotorSpeed));
        RequirePositive(MotorTorque, nameof(MotorTorque));
        RequirePositive(Mass, nameof(Mass));
        RequirePositive(WheelDiameter, nameof(WheelDiameter));
        RequirePositive(WheelSpacing, nameof(WheelSpacing));
        RequireNonnegative(LongitudinalTraction, nameof(LongitudinalTraction));
        RequireNonnegative(LateralTraction, nameof(LateralTraction));
        RequireNonnegative(RollingResistance, nameof(RollingResistance));
    }

    private static void RequirePositive(float value, string name)
    {
        if (!float.IsFinite(value) || value <= 0f)
        {
            throw new ArgumentOutOfRangeException(name, value, "Use a finite value greater than zero.");
        }
    }

    private static void RequireNonnegative(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0f)
        {
            throw new ArgumentOutOfRangeException(name, value, "Use a finite value of zero or greater.");
        }
    }
}

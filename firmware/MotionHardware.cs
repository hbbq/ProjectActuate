namespace ProjectActuate;

/// <summary>Signed motor power commands. Zero requests neutral output.</summary>
public interface IDriveCommands
{
    void SetMotorPowers(float left, float right);
}

public enum MotionKind
{
    DriveFor,
    TurnFor,
    DriveDistance,
    TurnAngle,
    DriveUntilDistance,
    DriveUntilContact,
    Wait,
    Stop,
}

public enum MotionStatus
{
    Idle,
    Running,
    Completed,
    Cancelled,
    Blocked,
    TimedOut,
    Failed,
}

/// <summary>Targets use seconds, metres or radians according to operation. Positive turns go left.</summary>
public sealed record MotionRequest(
    MotionKind Kind, double Target = 0, double Power = 0, double Timeout = 10,
    string? SensorId = null, double NoProgressTimeout = 2);

/// <summary>Elapsed is simulation time. Progress is a fraction. Estimates use signed metres or radians.</summary>
public readonly record struct MotionResult(
    MotionKind? Kind, MotionStatus Status, double Elapsed, double? Progress, double? Estimate, string Reason);

public readonly record struct MotionAvailability(bool Available, string Reason);

/// <summary>Installed drive capabilities and the bindings used for relative motion.</summary>
public readonly record struct MotionDriveProfile(
    bool CanDrive, bool CanTurn, double WheelDiameter, double MotorTurnsPerWheelTurn,
    string? LeftEncoderId, string? RightEncoderId, string? GyroId);

/// <summary>Metadata for one enabled sensor. Its revision changes when its configuration changes.</summary>
public readonly record struct FirmwareSensorInfo(
    string Id, SensorKind Kind, double FrequencyHz, int TicksPerRevolution = 0, int Revision = 0);

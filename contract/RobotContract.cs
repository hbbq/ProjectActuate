using System.Collections.Generic;

namespace ProjectActuate.RobotApi;

/// <summary>In-process C# binding for the robot contract. Calls return without waiting for physical completion.</summary>
public interface IRobot
{
    RobotIdentity Identity { get; }
    RobotTime Time { get; }
    IReadOnlyList<RobotComponent> Components { get; }
    IReadOnlyList<RobotCapability> Capabilities { get; }
    RobotOperation? ActiveOperation { get; }

    /// <summary>Check a command against the current catalog and state without submitting it.</summary>
    RobotValidation Validate(RobotCommand command);

    RobotSubmission Submit(RobotCommand command);
    RobotOperation? GetOperation(long id);
    RobotValidation Cancel(long id);
    RobotMeasurement ReadSensor(string id);

    /// <summary>Read retained events strictly after the supplied sequence, in sequence order.</summary>
    RobotEventBatch ReadEvents(long afterSequence = 0);
}

public sealed record ContractVersion(int Major, int Minor);
public sealed record RobotIdentity(string Id, string Name, ContractVersion ContractVersion);

/// <summary>Robot-local seconds within an epoch. Compare elapsed times only within the same epoch.</summary>
public readonly record struct RobotTime(long Epoch, double Seconds);

public sealed record RobotAvailability(bool Available, string? Code = null, string? Message = null);
public sealed record RobotComponent(string Id, string Kind, RobotAvailability Availability);
public sealed record RobotBinding(string Role, string ComponentId);
public sealed record RobotCapability(
    string Id, string Name, RobotAvailability Availability,
    IReadOnlyList<RobotParameter> Parameters, IReadOnlyList<RobotBinding> RequiredBindings);
public sealed record RobotParameter(
    string Id, string Description, RobotValueKind Kind, string? Unit = null, bool Required = true,
    double? Minimum = null, double? Maximum = null, bool ExcludesZero = false,
    RobotValue? Default = null, string? ComponentKind = null);

public enum RobotValueKind
{
    Number,
    Text,
    Integer,
    Boolean,
}

/// <summary>A scalar contract value. Enum ordinals have no protocol meaning.</summary>
public readonly record struct RobotValue
{
    private RobotValue(RobotValueKind kind, double? number = null, string? text = null,
        long? integer = null, bool? boolean = null)
    {
        Kind = kind;
        Number = number;
        Text = text;
        Integer = integer;
        Boolean = boolean;
    }

    public RobotValueKind Kind { get; }
    public double? Number { get; }
    public string? Text { get; }
    public long? Integer { get; }
    public bool? Boolean { get; }

    public static RobotValue FromNumber(double value) => new(RobotValueKind.Number, number: value);
    public static RobotValue FromText(string value) => new(RobotValueKind.Text, text: value);
    public static RobotValue FromInteger(long value) => new(RobotValueKind.Integer, integer: value);
    public static RobotValue FromBoolean(bool value) => new(RobotValueKind.Boolean, boolean: value);
}

public sealed record RobotCommand(string Id, IReadOnlyDictionary<string, RobotValue> Arguments);
public sealed record RobotValidation(bool IsValid, string Code, string Message);
public sealed record RobotSubmission(bool Accepted, long? OperationId, string Code, string Message);

public enum RobotOperationStatus
{
    Running,
    Completed,
    Cancelled,
    Blocked,
    TimedOut,
    Failed,
}

public enum RobotMeasurementStatus
{
    Pending,
    Valid,
    NoReturn,
    Unavailable,
    Invalid,
    Stale,
    Saturated,
}

public sealed record RobotQuantity(double Value, string Unit);
public sealed record RobotOperation(
    long Id, string CommandId, RobotOperationStatus Status, RobotTime StartedAt, RobotTime UpdatedAt,
    double ElapsedSeconds, double? Progress, RobotQuantity? Estimate, string Code, string Message);
public sealed record RobotMeasurement(
    string ComponentId, string? Kind, RobotMeasurementStatus Status, RobotTime? SampledAt,
    IReadOnlyDictionary<string, RobotValue> Values, string? Message = null);
public sealed record RobotEvent(
    long Sequence, RobotTime Time, string Kind, string Code, string Message,
    string? CommandId = null, long? OperationId = null, string? ComponentId = null);
public sealed record RobotEventBatch(IReadOnlyList<RobotEvent> Events, bool HistoryLost, long LatestSequence);

public static class RobotIds
{
    public const string DriveFor = "motion.drive_for";
    public const string TurnFor = "motion.turn_for";
    public const string DriveDistance = "motion.drive_distance";
    public const string TurnAngle = "motion.turn_angle";
    public const string DriveUntilDistance = "motion.drive_until_distance";
    public const string DriveUntilContact = "motion.drive_until_contact";
    public const string Wait = "motion.wait";
    public const string Stop = "motion.stop";
    public const string SetMotorPower = "motor.set_power";

    public const string Encoder = "sensor.encoder";
    public const string Gyroscope = "sensor.gyroscope";
    public const string Distance = "sensor.distance";
    public const string Contact = "sensor.contact";
    public const string Motor = "motor";
    public const string Drive = "drive";
}

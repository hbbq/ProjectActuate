using System.Collections.Generic;
using System.Numerics;

namespace ProjectActuate;

public enum SensorKind
{
    Encoder,
    Gyroscope,
    Distance,
    Contact,
}

public enum SensorStatus
{
    Pending,
    Valid,
    NoReturn,
    Saturated,
}

public abstract record SensorConfiguration(string Id, bool Enabled, double FrequencyHz)
{
    public abstract SensorKind Kind { get; }
}

public sealed record EncoderConfiguration(string Id, bool Enabled, double FrequencyHz, int TicksPerRevolution)
    : SensorConfiguration(Id, Enabled, FrequencyHz)
{
    public override SensorKind Kind => SensorKind.Encoder;
}

public sealed record GyroscopeConfiguration(string Id, bool Enabled, double FrequencyHz, double Resolution, double Range)
    : SensorConfiguration(Id, Enabled, FrequencyHz)
{
    public override SensorKind Kind => SensorKind.Gyroscope;
}

public sealed record DistanceConfiguration(
    string Id, bool Enabled, double FrequencyHz, Vector3 Position, Vector3 Direction, double Range, double Resolution)
    : SensorConfiguration(Id, Enabled, FrequencyHz)
{
    public override SensorKind Kind => SensorKind.Distance;
}

public sealed record ContactConfiguration(string Id, bool Enabled, double FrequencyHz, Vector3 Position, double Radius)
    : SensorConfiguration(Id, Enabled, FrequencyHz)
{
    public override SensorKind Kind => SensorKind.Contact;
}

public readonly record struct SensorDescriptor(string Id, SensorKind Kind);

/// <summary>Discover enabled components and read their latest samples.</summary>
public interface IRobotSensors
{
    IReadOnlyList<SensorDescriptor> AvailableSensors { get; }
    SensorMeasurement? ReadLatest(string id);
}

/// <summary>Time is elapsed simulation seconds. Pending means no sample has been taken.</summary>
public abstract record SensorMeasurement(double Time, SensorStatus Status);

/// <summary>Signed shaft counts and a finite-difference rate in radians per second.</summary>
public sealed record EncoderMeasurement(
    double Time, SensorStatus Status, long Ticks, long DeltaTicks, double? AngularVelocity)
    : SensorMeasurement(Time, Status);

/// <summary>Angular velocity in radians per second around the configured measurement axis.</summary>
public sealed record GyroscopeMeasurement(double Time, SensorStatus Status, double AngularVelocity)
    : SensorMeasurement(Time, Status);

/// <summary>Measured distance in metres. A no-return sample has a null distance.</summary>
public sealed record DistanceMeasurement(double Time, SensorStatus Status, double? Distance)
    : SensorMeasurement(Time, Status);

public sealed record ContactMeasurement(double Time, SensorStatus Status, bool Pressed)
    : SensorMeasurement(Time, Status);

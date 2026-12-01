using System;
using System.Collections.Generic;
using System.Linq;
using ProjectActuate.RobotApi;

namespace ProjectActuate;

internal static class VirtualRobotCommands
{
    internal sealed record Definition(string Id, string Name, MotionKind? Motion, IReadOnlyList<RobotParameter> Parameters);

    private static RobotParameter Number(string id, string description, string unit, double? min = null,
        double? max = null, bool nonzero = false, double? fallback = null) =>
        new(id, description, RobotValueKind.Number, unit, Required: fallback is null, Minimum: min,
            Maximum: max, ExcludesZero: nonzero,
            Default: fallback is double value ? RobotValue.FromNumber(value) : null);

    private static RobotParameter Component(string id, string description, string kind, bool required = true) =>
        new(id, description, RobotValueKind.Text, Required: required, ComponentKind: kind);

    private static readonly RobotParameter Duration = Number("duration_s", "Simulation duration", "s", 0, nonzero: true);
    private static readonly RobotParameter SignedPower = Number("power", "Signed motor power", "ratio", -1, 1, nonzero: true);
    private static readonly RobotParameter Magnitude = Number("power", "Motor power magnitude", "ratio", 0, 1, nonzero: true);
    private static readonly RobotParameter Timeout = Number("timeout_s", "Deadline after start", "s", 0, nonzero: true, fallback: 10);
    private static readonly RobotParameter NoProgress = Number("no_progress_s", "Minimum progress window", "s", 0, nonzero: true, fallback: 2);

    internal static IReadOnlyList<Definition> All { get; } = Array.AsReadOnly(new[]
    {
        Define(RobotIds.DriveFor, "Drive for time", MotionKind.DriveFor, Duration, SignedPower),
        Define(RobotIds.TurnFor, "Turn for time", MotionKind.TurnFor, Duration, SignedPower),
        Define(RobotIds.DriveDistance, "Drive distance", MotionKind.DriveDistance,
            Number("distance_m", "Signed encoder distance", "m", nonzero: true), Magnitude, Timeout, NoProgress),
        Define(RobotIds.TurnAngle, "Turn angle", MotionKind.TurnAngle,
            Number("angle_rad", "Signed relative angle", "rad", nonzero: true), Magnitude, Timeout, NoProgress,
            Component("sensor", "Yaw gyro override", RobotIds.Gyroscope, required: false)),
        Define(RobotIds.DriveUntilDistance, "Drive until distance", MotionKind.DriveUntilDistance,
            Number("threshold_m", "Distance at or below which drive ends", "m", 0), SignedPower,
            Component("sensor", "Distance sensor", RobotIds.Distance), Timeout),
        Define(RobotIds.DriveUntilContact, "Drive until contact", MotionKind.DriveUntilContact, SignedPower,
            Component("sensor", "Contact sensor", RobotIds.Contact), Timeout),
        Define(RobotIds.Wait, "Wait", MotionKind.Wait, Duration),
        Define(RobotIds.Stop, "Stop", MotionKind.Stop),
        Define(RobotIds.SetMotorPower, "Set motor power", null, Component("motor", "Motor channel", RobotIds.Motor),
            Number("power", "Signed motor power, including neutral", "ratio", -1, 1)),
    });

    internal static RobotCommand FromMotion(MotionRequest request)
    {
        var definition = All.FirstOrDefault(entry => entry.Motion == request.Kind);
        if (definition is null)
        {
            return new("unknown", new Dictionary<string, RobotValue>());
        }

        var arguments = new Dictionary<string, RobotValue>(StringComparer.Ordinal);
        foreach (var parameter in definition.Parameters)
        {
            if (parameter.Id == "sensor")
            {
                if (request.SensorId is not null)
                {
                    arguments[parameter.Id] = RobotValue.FromText(request.SensorId);
                }
                continue;
            }

            var value = parameter.Id switch
            {
                "power" => request.Power,
                "timeout_s" => request.Timeout,
                "no_progress_s" => request.NoProgressTimeout,
                _ => request.Target,
            };
            arguments[parameter.Id] = RobotValue.FromNumber(value);
        }

        return new(definition.Id, arguments);
    }

    internal static MotionRequest ToMotion(Definition definition, RobotCommand command)
    {
        double ReadNumber(string id, double defaultValue) =>
            command.Arguments.TryGetValue(id, out var value) ? value.Number ?? defaultValue : defaultValue;

        var kind = definition.Motion!.Value;
        double target = kind switch
        {
            MotionKind.DriveFor or MotionKind.TurnFor or MotionKind.Wait => ReadNumber("duration_s", 0),
            MotionKind.DriveDistance => ReadNumber("distance_m", 0),
            MotionKind.TurnAngle => ReadNumber("angle_rad", 0),
            MotionKind.DriveUntilDistance => ReadNumber("threshold_m", 0),
            _ => 0,
        };
        return new(kind, target, ReadNumber("power", 0), ReadNumber("timeout_s", 10),
            command.Arguments.TryGetValue("sensor", out var sensor) ? sensor.Text : null, ReadNumber("no_progress_s", 2));
    }

    private static Definition Define(string id, string name, MotionKind? motion, params RobotParameter[] parameters) =>
        new(id, name, motion, Array.AsReadOnly(parameters));
}

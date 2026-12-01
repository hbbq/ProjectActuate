using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using ProjectActuate.RobotApi;
using Definition = ProjectActuate.VirtualRobotCommands.Definition;

namespace ProjectActuate;

// Adapts the virtual hardware and its existing motion executor to the portable contract.
internal sealed class VirtualRobotAdapter(
    Func<double> clock,
    Func<IReadOnlyList<SensorConfiguration>> configurations,
    IRobotSensors sensors,
    Func<MotionDriveProfile> driveProfile,
    Func<MotionKind, string?, MotionAvailability> checkMotion,
    VirtualRobotAdapter.StartMotion startMotion,
    Func<MotionResult> readMotion,
    Action cancelMotion,
    Action<string, float> setPower) : IRobot
{
    internal delegate bool StartMotion(MotionRequest request, out string rejection);
    internal const string LeftMotorId = "motor.left";
    internal const string RightMotorId = "motor.right";
    private const string DriveId = "drive.base";
    private const int HistoryLimit = 64;
    private static readonly RobotValidation Success = new(true, "ok", "Accepted.");
    private static readonly IReadOnlyDictionary<string, RobotValue> EmptyValues =
        new ReadOnlyDictionary<string, RobotValue>(new Dictionary<string, RobotValue>());

    private readonly Dictionary<long, RobotOperation> _operations = [];
    private readonly Queue<long> _operationOrder = [];
    private readonly Queue<RobotEvent> _events = [];
    private RobotOperation? _active;
    private long _epoch;
    private long _lastId;
    private long _lastEvent;

    public RobotIdentity Identity { get; } = new("actuate.reference.virtual", "ProjectActuate reference robot", new(1, 0));
    public RobotTime Time => new(_epoch, clock());
    public RobotOperation? ActiveOperation => _active;

    public IReadOnlyList<RobotComponent> Components => Array.AsReadOnly(new[]
    {
        new RobotComponent(DriveId, RobotIds.Drive, new(true)),
        new RobotComponent(LeftMotorId, RobotIds.Motor, new(true)),
        new RobotComponent(RightMotorId, RobotIds.Motor, new(true)),
    }.Concat(configurations().Select(config => new RobotComponent(config.Id, SensorKindId(config.Kind),
        config.Enabled ? new(true) : new(false, "disabled", "Disabled in sensor settings.")))).ToArray());

    public IReadOnlyList<RobotCapability> Capabilities => Array.AsReadOnly(VirtualRobotCommands.All
        .Select(definition => Describe(definition, GetAvailability(definition))).ToArray());

    public RobotValidation Validate(RobotCommand command) => Prepare(command, out _, out _);

    public RobotSubmission Submit(RobotCommand command)
    {
        RobotValidation validation = Prepare(command, out var definition, out var request);
        if (!validation.IsValid)
        {
            return Reject(command.Id, validation);
        }

        RobotTime now = Time;
        if (request is not null && !startMotion(request, out string rejection))
        {
            return Reject(command.Id, new(false, "unavailable", rejection));
        }
        if (request is null)
        {
            setPower(command.Arguments["motor"].Text!, (float)command.Arguments["power"].Number!.Value);
        }

        long id = ++_lastId;
        bool immediate = request is null || request.Kind == MotionKind.Stop;
        Publish("command.accepted", "ok", "Command accepted.", command.Id, id);

        if (request?.Kind == MotionKind.Stop)
        {
            ObserveMotion("stopped");
        }

        var operation = new RobotOperation(id, definition!.Id, RobotOperationStatus.Running, now, now,
            0, null, null, "running", "Running.");
        // Finish the old operation before admitting a new entry to the bounded history.
        _operations.Add(id, operation);
        _operationOrder.Enqueue(id);
        if (_operationOrder.Count > HistoryLimit)
        {
            _operations.Remove(_operationOrder.Dequeue());
        }

        if (immediate)
        {
            var terminal = operation with { Status = RobotOperationStatus.Completed, Progress = 1, Code = "completed",
                Message = request is null ? "Motor power set." : "Zero motor power issued." };
            _operations[id] = terminal;
            PublishTerminal(terminal);
        }
        else
        {
            _active = operation;
            ObserveMotion();
        }

        return new(true, id, "ok", "Accepted.");
    }

    public RobotOperation? GetOperation(long id) => _operations.GetValueOrDefault(id);

    public RobotValidation Cancel(long id)
    {
        var active = _active;
        if (active is null || active.Id != id)
        {
            var operation = GetOperation(id);
            var rejection = operation is null
                ? new RobotValidation(false, "unknown_operation", "Operation is unknown or no longer retained.")
                : new RobotValidation(false, "not_running", "Operation is already terminal.");
            Publish("command.rejected", rejection.Code, rejection.Message, operation?.CommandId, id);
            return rejection;
        }

        cancelMotion();
        ObserveMotion("cancelled");
        return Success;
    }

    public RobotMeasurement ReadSensor(string id)
    {
        var config = configurations().FirstOrDefault(config => config.Id == id);
        if (config is null || !config.Enabled)
        {
            return new(id, config is null ? null : SensorKindId(config.Kind), RobotMeasurementStatus.Unavailable,
                null, EmptyValues, config is null ? "No sensor has this identifier." : "Sensor disabled.");
        }

        string kind = SensorKindId(config.Kind);
        var reading = sensors.ReadLatest(id);
        if (reading is null)
        {
            return new(id, kind, RobotMeasurementStatus.Unavailable, null, EmptyValues, "Sensor unavailable.");
        }
        if (reading.Status == SensorStatus.Pending)
        {
            return new(id, kind, RobotMeasurementStatus.Pending, null, EmptyValues);
        }

        RobotTime now = Time;
        if (!double.IsFinite(reading.Time) || reading.Time < 0 || reading.Time > now.Seconds + 1e-9)
        {
            return new(id, kind, RobotMeasurementStatus.Invalid, null, EmptyValues, "Invalid sample timestamp.");
        }

        RobotTime sampled = new(now.Epoch, reading.Time);
        if (now.Seconds - reading.Time > Math.Max(0.15, 3 / config.FrequencyHz) + 1e-9)
        {
            return new(id, kind, RobotMeasurementStatus.Stale, sampled, EmptyValues, "Sample is too old.");
        }

        if (config.Kind == SensorKind.Distance &&
            reading is DistanceMeasurement { Status: SensorStatus.NoReturn, Distance: null })
        {
            return new(id, kind, RobotMeasurementStatus.NoReturn, sampled, EmptyValues);
        }

        var values = new Dictionary<string, RobotValue>(StringComparer.Ordinal);
        switch (config.Kind, reading)
        {
            case (SensorKind.Encoder, EncoderMeasurement { Status: SensorStatus.Valid } encoder)
                when encoder.AngularVelocity is null || double.IsFinite(encoder.AngularVelocity.Value):
                values["ticks"] = RobotValue.FromInteger(encoder.Ticks);
                values["delta_ticks"] = RobotValue.FromInteger(encoder.DeltaTicks);
                if (encoder.AngularVelocity is double speed)
                {
                    values["angular_velocity_rad_s"] = RobotValue.FromNumber(speed);
                }
                break;
            case (SensorKind.Gyroscope, GyroscopeMeasurement { Status: SensorStatus.Valid or SensorStatus.Saturated } gyro)
                when double.IsFinite(gyro.AngularVelocity):
                values["angular_velocity_rad_s"] = RobotValue.FromNumber(gyro.AngularVelocity);
                break;
            case (SensorKind.Distance, DistanceMeasurement { Status: SensorStatus.Valid, Distance: double distance })
                when double.IsFinite(distance) && distance >= 0:
                values["distance_m"] = RobotValue.FromNumber(distance);
                break;
            case (SensorKind.Contact, ContactMeasurement { Status: SensorStatus.Valid } contact):
                values["pressed"] = RobotValue.FromBoolean(contact.Pressed);
                break;
            default:
                return new(id, kind, RobotMeasurementStatus.Invalid, sampled, EmptyValues, "Invalid sensor payload.");
        }

        return new(id, kind, reading.Status == SensorStatus.Saturated ? RobotMeasurementStatus.Saturated
            : RobotMeasurementStatus.Valid, sampled, new ReadOnlyDictionary<string, RobotValue>(values));
    }

    public RobotEventBatch ReadEvents(long afterSequence = 0)
    {
        long cursor = Math.Max(0, afterSequence);
        bool lost = _events.TryPeek(out var oldest) && cursor < oldest.Sequence - 1;
        return new(Array.AsReadOnly(_events.Where(entry => entry.Sequence > cursor).ToArray()), lost, _lastEvent);
    }

    internal void ObserveMotion(string? terminalCode = null)
    {
        if (_active is not { } active)
        {
            return;
        }

        MotionResult result = readMotion();
        RobotOperationStatus status = result.Status switch
        {
            MotionStatus.Running => RobotOperationStatus.Running,
            MotionStatus.Completed => RobotOperationStatus.Completed,
            MotionStatus.Cancelled => RobotOperationStatus.Cancelled,
            MotionStatus.Blocked => RobotOperationStatus.Blocked,
            MotionStatus.TimedOut => RobotOperationStatus.TimedOut,
            _ => RobotOperationStatus.Failed,
        };
        string code = status switch
        {
            RobotOperationStatus.Running => "running",
            RobotOperationStatus.Completed => "completed",
            RobotOperationStatus.Cancelled => terminalCode ?? "cancelled",
            RobotOperationStatus.Blocked => "blocked",
            RobotOperationStatus.TimedOut => "timed_out",
            _ => "failed",
        };
        RobotQuantity? estimate = result.Estimate is double value
            ? new(value, result.Kind == MotionKind.TurnAngle ? "rad" : "m") : null;
        var snapshot = active with
        {
            Status = status, UpdatedAt = Time, ElapsedSeconds = result.Elapsed,
            Progress = result.Progress, Estimate = estimate, Code = code, Message = result.Reason,
        };
        _operations[active.Id] = snapshot;
        if (status == RobotOperationStatus.Running)
        {
            _active = snapshot;
        }
        else
        {
            _active = null;
            PublishTerminal(snapshot);
        }
    }

    internal void Reset(Action reset)
    {
        if (_active is { } active)
        {
            RobotTime now = Time;
            var terminal = active with
            {
                Status = RobotOperationStatus.Cancelled, UpdatedAt = now,
                ElapsedSeconds = now.Seconds - active.StartedAt.Seconds, Code = "reset",
                Message = "Robot reset interrupted the operation.",
            };
            _operations[active.Id] = terminal;
            _active = null;
            PublishTerminal(terminal);
        }

        reset();
        _epoch++;
        Publish("robot.reset", "reset", "Robot clock and sampling history restarted.");
    }

    internal void ComponentChanged(SensorConfiguration before, SensorConfiguration after)
    {
        if (before.Enabled != after.Enabled)
        {
            Publish("component.availability_changed", after.Enabled ? "enabled" : "disabled",
                after.Enabled ? "Sensor enabled." : "Sensor disabled.", componentId: after.Id);
        }
    }

    private RobotValidation Prepare(RobotCommand command, out Definition? definition, out MotionRequest? request)
    {
        ArgumentNullException.ThrowIfNull(command);
        request = null;
        definition = VirtualRobotCommands.All.FirstOrDefault(entry => entry.Id == command.Id);
        if (definition is null)
        {
            return new(false, "unsupported_command", "The robot does not support this command identifier.");
        }

        var shape = RobotArgumentValidation.Validate(command,
            new(definition.Id, definition.Name, new(true), definition.Parameters, []));
        if (!shape.IsValid)
        {
            return shape;
        }

        if (_active is not null && definition.Motion != MotionKind.Stop)
        {
            return new(false, "busy", "An operation already owns the drive.");
        }

        foreach (var parameter in definition.Parameters)
        {
            if (parameter.ComponentKind is not { } expected ||
                !command.Arguments.TryGetValue(parameter.Id, out var argument))
            {
                continue;
            }

            var component = Components.FirstOrDefault(component => component.Id == argument.Text);
            if (component is null || component.Kind != expected)
            {
                return new(false, "invalid_argument", $"Argument {parameter.Id} must identify an installed {expected}.");
            }
            if (!component.Availability.Available)
            {
                return new(false, "unavailable", $"Component {component.Id} is unavailable.");
            }
        }

        if (definition.Motion is { } kind)
        {
            request = VirtualRobotCommands.ToMotion(definition, command);
            string argumentError = kind == MotionKind.Stop ? "" : MotionRunner.ValidateArguments(request);
            if (argumentError.Length > 0)
            {
                return new(false, "invalid_argument", argumentError);
            }

            var availability = checkMotion(kind, request.SensorId);
            if (!availability.Available)
            {
                return new(false, "unavailable", availability.Reason);
            }
        }

        return Success;
    }

    private RobotAvailability GetAvailability(Definition definition)
    {
        if (_active is not null && definition.Motion != MotionKind.Stop)
        {
            return new(false, "busy", "An operation already owns the drive.");
        }
        if (definition.Motion is not { } kind)
        {
            return new(true);
        }

        string? sensor = kind switch
        {
            MotionKind.DriveUntilDistance => Components.FirstOrDefault(item =>
                item.Kind == RobotIds.Distance && item.Availability.Available)?.Id,
            MotionKind.DriveUntilContact => Components.FirstOrDefault(item =>
                item.Kind == RobotIds.Contact && item.Availability.Available)?.Id,
            MotionKind.TurnAngle => AvailableYawGyro(),
            _ => null,
        };
        var availability = checkMotion(kind, sensor);
        return new(availability.Available, availability.Available ? null : "unavailable", availability.Reason);
    }

    private string? AvailableYawGyro() =>
        Components.FirstOrDefault(item => item.Id == driveProfile().GyroId && item.Availability.Available)?.Id
        ?? Components.FirstOrDefault(item => item.Kind == RobotIds.Gyroscope && item.Availability.Available)?.Id;

    private RobotCapability Describe(Definition definition, RobotAvailability availability)
    {
        var drive = driveProfile();
        var bindings = new List<RobotBinding>();
        if (definition.Motion is not (null or MotionKind.Wait or MotionKind.Stop))
        {
            bindings.Add(new("drive", DriveId));
        }
        if (definition.Motion == MotionKind.DriveDistance)
        {
            if (drive.LeftEncoderId is { } left) bindings.Add(new("left_encoder", left));
            if (drive.RightEncoderId is { } right) bindings.Add(new("right_encoder", right));
        }
        if (definition.Motion == MotionKind.TurnAngle && drive.GyroId is { } gyro)
        {
            bindings.Add(new("default_yaw_gyro", gyro));
        }
        return new(definition.Id, definition.Name, availability, definition.Parameters, bindings.AsReadOnly());
    }

    private RobotSubmission Reject(string commandId, RobotValidation validation)
    {
        Publish("command.rejected", validation.Code, validation.Message, commandId);
        return new(false, null, validation.Code, validation.Message);
    }

    private void PublishTerminal(RobotOperation terminal) =>
        Publish("operation.terminal", terminal.Code, terminal.Message, terminal.CommandId, terminal.Id);

    private void Publish(string kind, string code, string message,
        string? commandId = null, long? operationId = null, string? componentId = null)
    {
        _events.Enqueue(new(++_lastEvent, Time, kind, code, message, commandId, operationId, componentId));
        if (_events.Count > HistoryLimit)
        {
            _events.Dequeue();
        }
    }

    private static string SensorKindId(SensorKind kind) => kind switch
    {
        SensorKind.Encoder => RobotIds.Encoder,
        SensorKind.Gyroscope => RobotIds.Gyroscope,
        SensorKind.Distance => RobotIds.Distance,
        SensorKind.Contact => RobotIds.Contact,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

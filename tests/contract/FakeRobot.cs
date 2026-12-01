using System;
using System.Collections.Generic;
using System.Linq;
using ProjectActuate.RobotApi;

namespace ProjectActuate.ContractTests;

internal sealed class FakeRobot : IRobot
{
    private const int RetainedCount = 64;
    private static readonly RobotAvailability Ready = new(true);
    private static readonly RobotAvailability MissingEncoder = new(false, "unavailable", "Encoder disabled.");
    private static readonly IReadOnlyDictionary<string, RobotValue> EmptyValues = new Dictionary<string, RobotValue>();
    private readonly Dictionary<long, RobotOperation> _operations = new();
    private readonly Queue<RobotEvent> _events = new();
    private long _nextOperationId;
    private long _sequence;
    private double _waitDuration;

    public RobotIdentity Identity { get; } = new("fake", "Contract Test Robot", new ContractVersion(1, 0));
    public RobotTime Time { get; private set; }
    public RobotOperation? ActiveOperation { get; private set; }

    public IReadOnlyList<RobotComponent> Components { get; } =
    [
        new("drive.main", RobotIds.Drive, Ready),
        new("encoder.left", RobotIds.Encoder, MissingEncoder),
    ];

    public IReadOnlyList<RobotCapability> Capabilities { get; } =
    [
        new(RobotIds.Wait, "Wait", Ready, [new("duration_s", "Wait duration", RobotValueKind.Number, "s", Minimum: 0, ExcludesZero: true)], []),
        new(RobotIds.Stop, "Stop", Ready, [], []),
        new(RobotIds.DriveDistance, "Drive distance", MissingEncoder,
            [new("distance_m", "Target distance", RobotValueKind.Number, "m")], [new("left_encoder", "encoder.left")]),
    ];

    public RobotValidation Validate(RobotCommand command)
    {
        var capability = Capabilities.SingleOrDefault(item => item.Id == command.Id);
        if (capability is null)
        {
            return new(false, "unsupported_command", "The fake does not implement this command.");
        }

        var arguments = RobotArgumentValidation.Validate(command, capability);
        if (!arguments.IsValid)
        {
            return arguments;
        }

        if (!capability.Availability.Available)
        {
            return new(false, "unavailable", "Required component unavailable.");
        }

        return ActiveOperation is not null && command.Id != RobotIds.Stop
            ? new(false, "busy", "Another operation is active.")
            : new(true, "ok", "Command accepted.");
    }

    public RobotSubmission Submit(RobotCommand command)
    {
        var validation = Validate(command);
        if (!validation.IsValid)
        {
            Publish("command.rejected", validation.Code, validation.Message, command.Id);
            return new(false, null, validation.Code, validation.Message);
        }

        if (command.Id == RobotIds.Stop && ActiveOperation is { } active)
        {
            Finish(active, RobotOperationStatus.Cancelled, "stopped");
        }

        long id = ++_nextOperationId;
        var operation = new RobotOperation(id, command.Id, RobotOperationStatus.Running,
            Time, Time, 0, null, null, "running", "Operation accepted.");
        _operations.Add(id, operation);
        if (_operations.Count > RetainedCount)
        {
            _operations.Remove(_operations.Keys.Min());
        }

        ActiveOperation = operation;
        Publish("command.accepted", "ok", "Operation accepted.", operation.CommandId, operation.Id);
        if (command.Id == RobotIds.Wait)
        {
            _waitDuration = command.Arguments["duration_s"].Number!.Value;
        }
        else
        {
            Finish(operation, RobotOperationStatus.Completed, "completed");
        }

        return new(true, id, "ok", "Operation accepted.");
    }

    public RobotOperation? GetOperation(long id) => _operations.GetValueOrDefault(id);

    public RobotValidation Cancel(long id)
    {
        if (ActiveOperation is not { } active || active.Id != id)
        {
            return _operations.ContainsKey(id)
                ? new(false, "not_running", "Operation is already terminal.")
                : new(false, "unknown_operation", "Operation is unknown or no longer retained.");
        }

        Finish(active, RobotOperationStatus.Cancelled, "cancelled");
        return new(true, "ok", "Operation cancelled.");
    }

    public RobotMeasurement ReadSensor(string id) => id == "encoder.left"
        ? new(id, RobotIds.Encoder, RobotMeasurementStatus.Unavailable, null, EmptyValues, "Encoder disabled.")
        : new(id, null, RobotMeasurementStatus.Unavailable, null, EmptyValues, "Unknown sensor.");

    public RobotEventBatch ReadEvents(long afterSequence = 0)
    {
        bool historyLost = _events.TryPeek(out var oldest) && afterSequence < oldest.Sequence - 1;
        return new(_events.Where(item => item.Sequence > afterSequence).ToArray(), historyLost, _sequence);
    }

    internal void Advance(double seconds)
    {
        Time = Time with { Seconds = Time.Seconds + seconds };
        if (ActiveOperation is not { } active)
        {
            return;
        }

        double elapsed = Time.Seconds - active.StartedAt.Seconds;
        if (elapsed >= _waitDuration)
        {
            Finish(active, RobotOperationStatus.Completed, "completed");
        }
        else
        {
            _operations[active.Id] = ActiveOperation = active with { UpdatedAt = Time, ElapsedSeconds = elapsed };
        }
    }

    private void Finish(RobotOperation source, RobotOperationStatus status, string code)
    {
        var result = source with
        {
            Status = status,
            UpdatedAt = Time,
            ElapsedSeconds = Time.Seconds - source.StartedAt.Seconds,
            Code = code,
            Message = $"Operation {status}.",
        };
        _operations[result.Id] = result;
        ActiveOperation = null;
        Publish("operation.terminal", result.Code, result.Message, result.CommandId, result.Id);
    }

    private void Publish(string kind, string code, string message, string commandId, long? operationId = null)
    {
        _events.Enqueue(new RobotEvent(++_sequence, Time, kind, code, message, commandId, operationId));
        if (_events.Count > RetainedCount)
        {
            _events.Dequeue();
        }
    }
}

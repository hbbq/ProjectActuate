using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ProjectActuate.RobotApi;

namespace ProjectActuate.ContractTests;

/// <summary>Contract-only client checks shared by the fake and the simulator adapter.</summary>
internal static class RobotContractChecks
{
    internal static async Task Run(IRobot robot, Func<double, Task> advance)
    {
        Require(!string.IsNullOrWhiteSpace(robot.Identity.Id) && !string.IsNullOrWhiteSpace(robot.Identity.Name) &&
            robot.Identity.ContractVersion.Major >= 0 && robot.Identity.ContractVersion.Minor >= 0,
            "The robot should expose its identity and contract version.");
        Require(robot.Components.Count > 0 &&
            robot.Components.Select(item => item.Id).Distinct().Count() == robot.Components.Count &&
            robot.Capabilities.Select(item => item.Id).Distinct().Count() == robot.Capabilities.Count,
            "Capability and component IDs should be unique within their respective catalogs.");
        Require(robot.Capabilities.Single(item => item.Id == RobotIds.Wait).Availability.Available &&
            robot.Capabilities.Single(item => item.Id == RobotIds.Stop).Availability.Available,
            "Both bindings should advertise wait and stop.");

        var initial = robot.Time;
        long cursor = robot.ReadEvents().LatestSequence;
        var wait = Command(RobotIds.Wait, ("duration_s", RobotValue.FromNumber(0.25)));
        Require(robot.Validate(wait).IsValid && robot.Time == initial && robot.ActiveOperation is null &&
            robot.ReadEvents().LatestSequence == cursor,
            "Validating a command should leave the robot and event stream unchanged.");

        foreach (var invalid in new[]
        {
            Command(RobotIds.Wait),
            Command(RobotIds.Wait, ("duration_s", RobotValue.FromText("0.25"))),
            Command(RobotIds.Wait, ("duration_s", RobotValue.FromInteger(1))),
            Command(RobotIds.Wait, ("duration_s", RobotValue.FromNumber(double.NaN))),
            Command(RobotIds.Wait, ("duration_s", RobotValue.FromNumber(0.25)), ("extra", RobotValue.FromBoolean(true))),
        })
        {
            var validation = robot.Validate(invalid);
            var rejection = robot.Submit(invalid);
            Require(!validation.IsValid && validation.Code == "invalid_argument" &&
                !rejection.Accepted && rejection.OperationId is null && rejection.Code == validation.Code,
                "Malformed commands should receive a typed validation error without allocating an operation ID.");
        }

        var unsupported = robot.Submit(Command("test.unsupported"));
        Require(!unsupported.Accepted && unsupported.OperationId is null && unsupported.Code == "unsupported_command",
            "An unknown command ID should receive the unsupported-command error.");
        Require(robot.ActiveOperation is null, "Rejected commands should leave the robot idle.");

        long cancelledId = Submit(robot, wait);
        var running = Operation(robot, cancelledId);
        Require(running.Status == RobotOperationStatus.Running && robot.ActiveOperation?.Id == cancelledId &&
            running.StartedAt.Epoch == initial.Epoch,
            "Accepted wait should be queryable as the active operation.");
        var competing = robot.Submit(wait);
        Require(!competing.Accepted && competing.OperationId is null && robot.ActiveOperation?.Id == cancelledId,
            "A competing command should preserve the active operation.");
        Require(!robot.Cancel(cancelledId + 999).IsValid && robot.ActiveOperation?.Id == cancelledId,
            "Cancellation must address the active operation by ID.");
        Require(robot.Cancel(cancelledId).IsValid && robot.ActiveOperation is null &&
            Operation(robot, cancelledId).Status == RobotOperationStatus.Cancelled,
            "An addressed cancellation should retain its terminal status.");

        long completedId = Submit(robot, wait);
        await advance(0.1);
        Require(Operation(robot, completedId).Status == RobotOperationStatus.Running,
            "A wait should remain active before the requested robot-time duration.");
        await advance(0.25);
        var completed = Operation(robot, completedId);
        Require(completedId > cancelledId && completed.Status == RobotOperationStatus.Completed &&
            completed.ElapsedSeconds >= 0.25 - 0.00001 && completed.UpdatedAt.Epoch == initial.Epoch &&
            robot.Time.Seconds > initial.Seconds,
            "A wait should complete in robot time and leave the earlier operation ID intact.");

        long interruptedId = Submit(robot, wait);
        long stopId = Submit(robot, Command(RobotIds.Stop));
        Require(stopId > interruptedId && interruptedId > completedId && robot.ActiveOperation is null &&
            Operation(robot, interruptedId) is { Status: RobotOperationStatus.Cancelled, Code: "stopped" } &&
            Operation(robot, stopId) is { Status: RobotOperationStatus.Completed, Code: "completed" },
            "A Stop command should be a separate completed operation and cancel the interrupted operation.");

        var batch = robot.ReadEvents(cursor);
        Require(batch.Events.Any(item => item.OperationId == cancelledId && item.Kind == "operation.terminal") &&
            batch.Events.Any(item => item.OperationId == completedId && item.Kind == "command.accepted") &&
            batch.Events.Any(item => item.CommandId == "test.unsupported" && item.OperationId is null &&
                item.Kind == "command.rejected" && item.Code == "unsupported_command"),
            "Events should identify accepted, rejected, and terminal command activity without inventing operation IDs.");
        RequireOrderedEvents(batch);
        Require(robot.ReadEvents(batch.LatestSequence).Events.Count == 0,
            "Reading at the latest sequence should yield no duplicate events.");
    }

    internal static void CheckBoundedHistory(IRobot robot)
    {
        var stop = Command(RobotIds.Stop);
        long oldCursor = robot.ReadEvents().LatestSequence;
        long first = Submit(robot, stop);
        long recent = first;
        for (int index = 0; index < 70; index++)
        {
            long next = Submit(robot, stop);
            Require(next > recent, "Accepted operations should get monotonically increasing IDs.");
            recent = next;
        }

        var retained = robot.ReadEvents(oldCursor);
        Require(robot.GetOperation(first) is null && Operation(robot, recent).Status == RobotOperationStatus.Completed &&
            retained.HistoryLost && retained.Events.Count is > 0 and <= 64,
            "The adapter should bound operation and event history, reporting loss to an outdated cursor.");
        RequireOrderedEvents(retained);
        Require(retained.Events[0].Sequence > oldCursor + 1 &&
            robot.ReadEvents(retained.Events[0].Sequence).Events.All(item => item.Sequence > retained.Events[0].Sequence) &&
            robot.ReadEvents(retained.LatestSequence).Events.Count == 0,
            "Event replay should resume strictly after the cursor, including after history retention.");
    }

    internal static void RequireOrderedEvents(RobotEventBatch batch)
    {
        long previous = 0;
        foreach (var item in batch.Events)
        {
            Require(item.Sequence > previous && item.Sequence <= batch.LatestSequence &&
                !string.IsNullOrWhiteSpace(item.Kind) && !string.IsNullOrWhiteSpace(item.Code),
                "Events should be ordered, coded, and bounded by the reported latest sequence.");
            previous = item.Sequence;
        }
    }

    internal static RobotCommand Command(string id, params (string Key, RobotValue Value)[] arguments) =>
        new(id, arguments.ToDictionary(argument => argument.Key, argument => argument.Value, StringComparer.Ordinal));

    internal static long Submit(IRobot robot, RobotCommand command)
    {
        var result = robot.Submit(command);
        Require(result.Accepted && result.OperationId is > 0,
            $"{command.Id} rejected with {result.Code}. {result.Message}");
        return result.OperationId!.Value;
    }

    internal static RobotOperation Operation(IRobot robot, long id) =>
        robot.GetOperation(id) ?? throw new InvalidOperationException($"Missing operation {id}.");

    internal static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

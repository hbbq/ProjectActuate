using System;
using System.Collections.Generic;
using ProjectActuate.RobotApi;
using static ProjectActuate.ContractTests.RobotContractChecks;

namespace ProjectActuate;

internal static class AvmBusChecks
{
    internal static void Run()
    {
        CheckDeviceValues();
        CheckSystemCalls();
        Godot.GD.Print("PASS AVM ABI conversions, latched 64-bit reads, packed operation IDs, and operation ownership.");
    }

    private static void CheckDeviceValues()
    {
        var robot = new RobotFixture();
        var bus = new AvmRobotBus(robot);
        robot.SetReading("encoder.left", RobotIds.Encoder, RobotMeasurementStatus.Valid,
            ("ticks", RobotValue.FromInteger(unchecked((long)0xffffffff12345678UL))),
            ("delta_ticks", RobotValue.FromInteger(-3)),
            ("angular_velocity_rad_s", RobotValue.FromNumber(-1.333)));
        ExpectRead(bus, 0x10, 0, 0x5678, 0);

        robot.SetReading("encoder.left", RobotIds.Encoder, RobotMeasurementStatus.Valid,
            ("ticks", RobotValue.FromInteger(0x0000000100009876)),
            ("delta_ticks", RobotValue.FromInteger(4)),
            ("angular_velocity_rad_s", RobotValue.FromNumber(0.5)));
        ExpectRead(bus, 0x10, 1, 0x1234, 0);
        ExpectRead(bus, 0x10, 3, 0xffff, 0);
        ExpectRead(bus, 0x10, 4, 0xfffd, 0);
        ExpectRead(bus, 0x10, 7, 0xffff, 0);
        ExpectRead(bus, 0x10, 8, unchecked((ushort)-1333), 0);
        ExpectRead(bus, 0x10, 0, 0x9876, 0);
        ExpectRead(bus, 0x10, 2, 1, 0);
        ExpectRead(bus, 0x10, 8, 500, 0);

        robot.SetReading("gyro.yaw", RobotIds.Gyroscope, RobotMeasurementStatus.Saturated,
            ("angular_velocity_rad_s", RobotValue.FromNumber(-91)));
        ExpectRead(bus, 0x20, 0, 0x8000, 7);
        robot.SetReading("distance.front", RobotIds.Distance, RobotMeasurementStatus.Valid,
            ("distance_m", RobotValue.FromNumber(80)));
        ExpectRead(bus, 0x30, 0, 0xffff, 7);
        robot.SetReading("distance.rear", RobotIds.Distance, RobotMeasurementStatus.Stale);
        ExpectRead(bus, 0x31, 0, 0, 6);
        robot.SetReading("contact.front", RobotIds.Contact, RobotMeasurementStatus.Valid, ("pressed", RobotValue.FromBoolean(true)));
        ExpectRead(bus, 0x40, 0, 1, 0);
        robot.SetReading("contact.rear", RobotIds.Contact, RobotMeasurementStatus.Valid);
        ExpectRead(bus, 0x41, 0, 0, 5);

        Require(bus.Write(2, 0, unchecked((ushort)-450)) == 0 &&
            robot.LastCommand is { Id: RobotIds.SetMotorPower } write &&
            write.Arguments["motor"].Text == "motor.right" && write.Arguments["power"].Number == -0.45,
            "A signed OUT value should map to the typed contract motor command.");
    }

    private static void CheckSystemCalls()
    {
        var robot = new RobotFixture();
        var bus = new AvmRobotBus(robot);
        Span<ushort> registers = stackalloc ushort[8];

        bus.SystemCall(0x00, registers);
        Require(registers[7] == 0 && Unpack(registers) == 4294967500UL,
            "Robot time should be encoded as unsigned 64-bit milliseconds.");
        bus.SystemCall(0x01, registers);
        Require(registers[7] == 0 && Unpack(registers) == (ulong)robot.Time.Epoch,
            "Robot epoch should preserve all of its packed words.");

        registers.Clear();
        registers[0] = unchecked((ushort)-600);
        registers[1] = 650;
        registers[2] = 3000;
        registers[3] = 1200;
        bus.SystemCall(0x12, registers);
        Require(registers[7] == 0 && Unpack(registers) == (ulong)RobotFixture.OperationId &&
            robot.LastCommand is { Id: RobotIds.DriveDistance } drive &&
            drive.Arguments["distance_m"].Number == -0.6 && drive.Arguments["power"].Number == 0.65 &&
            drive.Arguments["timeout_s"].Number == 3 && drive.Arguments["no_progress_s"].Number == 1.2,
            "Drive distance arguments should map from signed millimetres, permille, and milliseconds.");
        bus.SystemCall(0x18, registers);
        Require(registers[7] == 0 && registers[4] == 1 && registers[5] == 250 && registers[6] == 750 &&
            Unpack(registers) == (ulong)RobotFixture.OperationId,
            "Polling should preserve the operation ID while reporting status, progress and elapsed time.");

        new AvmRobotBus(robot).SystemCall(0x19, registers);
        Require(registers[7] == 9 && robot.ActiveOperation is not null,
            "An AVM client should not cancel an operation it does not own.");
        bus.SystemCall(0x19, registers);
        Require(registers[7] == 0 && robot.ActiveOperation is null && Unpack(registers) == (ulong)RobotFixture.OperationId,
            "The original AVM owner should be able to cancel the same full-width operation ID.");
        bus.SystemCall(0x18, registers);
        Require(registers[7] == 0 && registers[4] == 3, "Polling should retain a cancelled operation result.");

        registers.Clear();
        registers[3] = 0x40;
        bus.SystemCall(0x14, registers);
        Require(registers[7] == 1 && robot.LastCommand?.Id == RobotIds.DriveDistance,
            "A contact port must not satisfy the range-service binding.");
    }

    private static void ExpectRead(AvmRobotBus bus, ushort port, ushort property, ushort expectedValue, ushort expectedStatus)
    {
        ushort value = bus.Read(port, property, out ushort status);
        Require(value == expectedValue && status == expectedStatus,
            $"Port {port:X4}:{property}: expected {expectedValue:X4}/status {expectedStatus}, got {value:X4}/status {status}.");
    }

    private static ulong Unpack(ReadOnlySpan<ushort> registers) =>
        (ulong)registers[0] | ((ulong)registers[1] << 16) | ((ulong)registers[2] << 32) | ((ulong)registers[3] << 48);

    private sealed class RobotFixture : IRobot
    {
        internal const long OperationId = 0x00023456789abcde;
        private readonly Dictionary<string, RobotMeasurement> _readings = [];
        private RobotOperation? _operation;

        public RobotIdentity Identity { get; } = new("test.robot", "Test robot", new(1, 0));
        public RobotTime Time { get; } = new(0x00123456789abcde, 4294967.5);
        public IReadOnlyList<RobotComponent> Components { get; } =
        [
            new("motor.left", RobotIds.Motor, new(true)),
            new("motor.right", RobotIds.Motor, new(true)),
        ];
        public IReadOnlyList<RobotCapability> Capabilities => [];
        public RobotOperation? ActiveOperation => _operation is { Status: RobotOperationStatus.Running } ? _operation : null;
        internal RobotCommand? LastCommand { get; private set; }

        public RobotValidation Validate(RobotCommand command) => new(true, "ok", "Fixture accepts this command.");
        public RobotSubmission Submit(RobotCommand command)
        {
            LastCommand = command;
            RobotOperationStatus status = command.Id == RobotIds.SetMotorPower
                ? RobotOperationStatus.Completed : RobotOperationStatus.Running;
            _operation = new(OperationId, command.Id, status, Time, Time, 0.75, 0.25, null, "ok", "Fixture operation.");
            return new(true, OperationId, "ok", "Fixture accepted command.");
        }

        public RobotOperation? GetOperation(long id) => id == OperationId ? _operation : null;

        public RobotValidation Cancel(long id)
        {
            Require(id == OperationId && ActiveOperation is not null, "Fixture received cancellation for the wrong operation.");
            _operation = _operation! with { Status = RobotOperationStatus.Cancelled, Code = "cancelled" };
            return new(true, "ok", "Fixture cancelled operation.");
        }

        public RobotMeasurement ReadSensor(string id) => _readings.TryGetValue(id, out var reading)
            ? reading : new(id, null, RobotMeasurementStatus.Unavailable, null, new Dictionary<string, RobotValue>());

        public RobotEventBatch ReadEvents(long afterSequence = 0) => new([], false, 0);

        internal void SetReading(string id, string kind, RobotMeasurementStatus status, params (string Key, RobotValue Value)[] values) =>
            _readings[id] = new(id, kind, status, Time, Command("", values).Arguments);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using static ProjectActuate.SensorBankChecks;

namespace ProjectActuate;

internal static class MotionRunnerChecks
{
    private const string Left = "encoder.left";
    private const string Right = "encoder.right";
    private const string Gyro = "gyro.yaw";
    private const string Range = "distance.front";
    private const string Contact = "contact.rear";

    internal static void Run()
    {
        CheckTimedCommandsAndLifecycle();
        CheckMeasuredMovement();
        CheckTriggeredMovement();
        CheckSensorAvailabilityAndFailures();
        CheckBlockedAndTimedOut();
    }

    private static void CheckTimedCommandsAndLifecycle()
    {
        var fixture = new Fixture();
        Require(fixture.Runner.GetAvailability(MotionKind.DriveFor).Available &&
            fixture.Runner.GetAvailability(MotionKind.TurnFor).Available &&
            fixture.Runner.GetAvailability(MotionKind.Wait).Available &&
            fixture.Runner.GetAvailability(MotionKind.Stop).Available,
            "The timed operations, wait and stop must work with all sensors absent.");

        fixture.Start(new(MotionKind.DriveFor, Target: 0.4, Power: -0.5));
        fixture.ExpectCommand(-0.5f, -0.5f);
        fixture.Runner.Update(0.25);
        var running = fixture.Runner.Result;
        Require(running.Status == MotionStatus.Running && Near(running.Elapsed, 0.25),
            "DriveFor should use elapsed simulation time.");
        Require(!fixture.Runner.TryStart(new(MotionKind.TurnFor, Target: 0.25, Power: 0.5), 0.25, out var conflict) &&
            !string.IsNullOrWhiteSpace(conflict) && fixture.Runner.Result == running,
            "Conflicting requests must leave the current operation intact.");
        fixture.ExpectCommand(-0.5f, -0.5f);
        fixture.Runner.Update(0.45);
        fixture.ExpectTerminal(MotionStatus.Completed);

        fixture.Start(new(MotionKind.TurnFor, Target: 0.2, Power: 0.6), 1);
        fixture.ExpectCommand(-0.6f, 0.6f);
        fixture.Runner.Cancel("Test cancellation");
        fixture.ExpectTerminal(MotionStatus.Cancelled);
        Require(!string.IsNullOrWhiteSpace(fixture.Runner.Result.Reason), "Cancellation should explain its status.");

        fixture.SetMotorPowers(1, -1);
        fixture.Start(new(MotionKind.Wait, Target: 0.3), 2);
        fixture.ExpectCommand(0, 0);
        fixture.Runner.Update(2.2);
        Require(fixture.Runner.IsActive, "Wait must retain authority until its simulated duration expires.");
        fixture.Runner.Update(2.35);
        fixture.ExpectTerminal(MotionStatus.Completed);

        fixture.Start(new(MotionKind.DriveFor, Target: 1, Power: 0.5), 3);
        fixture.Runner.Stop();
        fixture.ExpectTerminal(MotionStatus.Cancelled);
        fixture.Start(new(MotionKind.Stop), 4);
        fixture.ExpectTerminal(MotionStatus.Completed);

        fixture.SetMotorPowers(1, 1);
        fixture.Runner.Reset();
        fixture.ExpectTerminal(MotionStatus.Idle);
        Require(fixture.Runner.Result.Kind is null && Near(fixture.Runner.Result.Elapsed, 0),
            "Reset should clear the operation result and elapsed time.");
        Godot.GD.Print("PASS firmware timing, conflicts, cancellation, wait, stop, and safe neutral output.");
    }

    private static void CheckMeasuredMovement()
    {
        var fixture = new Fixture();
        fixture.Add(Left, SensorKind.Encoder, new EncoderMeasurement(0, SensorStatus.Valid, 500, 0, null), ticks: 1000);
        fixture.Add(Right, SensorKind.Encoder, new EncoderMeasurement(0, SensorStatus.Valid, -300, 0, null), ticks: 1000);
        fixture.Start(new(MotionKind.DriveDistance, Target: 0.48, Power: 0.7));
        fixture.ExpectCommand(0.7f, 0.7f);

        fixture.SetReading(Left, new EncoderMeasurement(0.1, SensorStatus.Valid, 900, 400, null));
        fixture.SetReading(Right, new EncoderMeasurement(0.1, SensorStatus.Valid, -100, 200, null));
        fixture.Runner.Update(0.1);
        Require(fixture.Runner.IsActive && fixture.Runner.Result.Estimate is { } progress && Near(progress, 0.15),
            "The distance estimate should average both calibrated encoder deltas, accounting for the drive ratio.");
        fixture.SetReading(Left, new EncoderMeasurement(0.2, SensorStatus.Valid, 1600, 700, null));
        fixture.SetReading(Right, new EncoderMeasurement(0.2, SensorStatus.Valid, 700, 800, null));
        fixture.Runner.Update(0.2);
        fixture.ExpectTerminal(MotionStatus.Completed);
        Require(fixture.Runner.Result.Estimate is { } distance && Near(distance, 0.525),
            "Encoder completion should retain its distance estimate.");

        fixture.Add(Gyro, SensorKind.Gyroscope, new GyroscopeMeasurement(0.95, SensorStatus.Valid, -2));
        fixture.Start(new(MotionKind.TurnAngle, Target: -0.45, Power: 0.6), 1);
        Require(fixture.CommandLeft > 0 && fixture.CommandRight < 0,
            "Negative angles should turn right with positive power magnitude.");
        fixture.SetReading(Gyro, new GyroscopeMeasurement(1.1, SensorStatus.Valid, -2));
        fixture.Runner.Update(1.1);
        Require(fixture.Runner.Result.Estimate is { } angle && Near(angle, -0.2),
            "Angle integration should clip the first gyro interval to operation start.");
        fixture.Runner.Update(1.18);
        Require(fixture.Runner.Result.Estimate is { } sameAngle && Near(sameAngle, -0.2),
            "Polling the same gyro sample must not integrate it twice.");
        fixture.SetReading(Gyro, new GyroscopeMeasurement(1.22, SensorStatus.Valid, -3));
        fixture.Runner.Update(1.23);
        fixture.ExpectTerminal(MotionStatus.Completed);
        Require(fixture.Runner.Result.Estimate is { } finalAngle && Near(finalAngle, -0.5),
            "The gyro estimate should integrate sampled rates with their timestamps.");
        Godot.GD.Print("PASS encoder ratio and signed, timestamped gyro integration.");
    }

    private static void CheckTriggeredMovement()
    {
        var fixture = new Fixture();
        fixture.Add(Range, SensorKind.Distance, new DistanceMeasurement(0, SensorStatus.NoReturn, null));
        fixture.Start(new(MotionKind.DriveUntilDistance, Target: 0.4, Power: 0.7, SensorId: Range));
        fixture.ExpectCommand(0.7f, 0.7f);
        fixture.SetReading(Range, new DistanceMeasurement(0.1, SensorStatus.Valid, 0.65));
        fixture.Runner.Update(0.1);
        Require(fixture.Runner.IsActive, "A fresh no-return or out-of-threshold reading should allow continued driving.");
        fixture.SetReading(Range, new DistanceMeasurement(0.2, SensorStatus.Valid, 0.4));
        fixture.Runner.Update(0.2);
        fixture.ExpectTerminal(MotionStatus.Completed);

        fixture.SetReading(Range, new DistanceMeasurement(0.4, SensorStatus.Valid, 0));
        fixture.Start(new(MotionKind.DriveUntilDistance, Target: 0, Power: 0.7, SensorId: Range), 0.4);
        fixture.ExpectTerminal(MotionStatus.Completed);
        Require(Near(fixture.Runner.Result.Elapsed, 0), "An already satisfied threshold should complete immediately.");

        const string otherContact = "contact.front";
        fixture.Add(Contact, SensorKind.Contact, new ContactMeasurement(1, SensorStatus.Valid, false));
        fixture.Add(otherContact, SensorKind.Contact, new ContactMeasurement(1, SensorStatus.Valid, true));
        fixture.Start(new(MotionKind.DriveUntilContact, Power: -0.4, SensorId: Contact), 1);
        fixture.ExpectCommand(-0.4f, -0.4f);
        Require(fixture.Runner.IsActive, "An unrelated pressed bumper should not satisfy contact selection.");
        fixture.SetReading(Contact, new ContactMeasurement(1.1, SensorStatus.Valid, true));
        fixture.Runner.Update(1.1);
        fixture.ExpectTerminal(MotionStatus.Completed);
        Godot.GD.Print("PASS safe neutral output on selected distance and contact triggers.");
    }

    private static void CheckSensorAvailabilityAndFailures()
    {
        var fixture = new Fixture();
        Require(!fixture.Runner.GetAvailability(MotionKind.DriveDistance).Available &&
            !fixture.Runner.GetAvailability(MotionKind.TurnAngle).Available &&
            !fixture.Runner.GetAvailability(MotionKind.DriveUntilDistance, Range).Available,
            "Discovery should report capabilities that lack their required enabled sensors.");
        Require(!fixture.Runner.TryStart(new(MotionKind.DriveFor, Target: -0.4, Power: double.NaN), 0, out var invalid) &&
            !string.IsNullOrWhiteSpace(invalid) && fixture.Runner.Result.Status == MotionStatus.Idle,
            "Invalid arguments must reject a request without acquiring the drive.");

        fixture.Add(Gyro, SensorKind.Gyroscope, new GyroscopeMeasurement(0, SensorStatus.Valid, 1));
        fixture.Add(Range, SensorKind.Distance, new DistanceMeasurement(0, SensorStatus.Valid, 1));
        Require(fixture.Runner.GetAvailability(MotionKind.TurnAngle).Available &&
            fixture.Runner.GetAvailability(MotionKind.DriveUntilDistance, Range).Available &&
            !fixture.Runner.GetAvailability(MotionKind.DriveUntilContact, Range).Available &&
            !fixture.Runner.GetAvailability(MotionKind.DriveUntilDistance, Gyro).Available,
            "Capability discovery should distinguish sensors by role and type.");

        fixture.Start(new(MotionKind.TurnAngle, Target: 1, Power: 0.5));
        fixture.SetReading(Gyro, new GyroscopeMeasurement(0.1, SensorStatus.Saturated, 8));
        fixture.Runner.Update(0.1);
        fixture.ExpectTerminal(MotionStatus.Failed);

        fixture.SetReading(Range, new DistanceMeasurement(0.2, SensorStatus.Valid, 1));
        fixture.Start(new(MotionKind.DriveUntilDistance, Target: 0.25, Power: 0.5, SensorId: Range), 0.2);
        fixture.Runner.Update(0.75);
        fixture.ExpectTerminal(MotionStatus.Failed);

        fixture.SetReading(Range, new DistanceMeasurement(1, SensorStatus.Valid, 1));
        fixture.Start(new(MotionKind.DriveUntilDistance, Target: 0.25, Power: 0.5, SensorId: Range), 1);
        fixture.Disable(Range);
        fixture.Runner.Update(1.1);
        fixture.ExpectTerminal(MotionStatus.Failed);
        Require(!fixture.Runner.GetAvailability(MotionKind.DriveUntilDistance, Range).Available &&
            !fixture.Runner.TryStart(new(MotionKind.DriveUntilDistance, Target: 0.25, Power: 0.5, SensorId: Range),
                1.1, out _),
            "An absent distance sensor should fail an active operation and prevent a restart.");
        fixture.Add(Range, SensorKind.Distance, new DistanceMeasurement(0, SensorStatus.Pending, null));
        fixture.Start(new(MotionKind.DriveUntilDistance, Target: 0.25, Power: 0.5, SensorId: Range), 2);
        fixture.ExpectCommand(0, 0);
        Require(fixture.Runner.IsActive, "An installed sensor can start its operation while its first sample is pending.");
        fixture.SetReading(Range, new DistanceMeasurement(2.1, SensorStatus.NoReturn, null));
        fixture.Runner.Update(2.1);
        fixture.ExpectCommand(0.5f, 0.5f);
        fixture.SetReading(Range, new DistanceMeasurement(2.2, SensorStatus.NoReturn, 0.2));
        fixture.Runner.Update(2.2);
        fixture.ExpectTerminal(MotionStatus.Failed);

        fixture.SetReading(Range, new DistanceMeasurement(2.3, SensorStatus.Valid, 1));
        fixture.Start(new(MotionKind.DriveUntilDistance, Target: 0.25, Power: 0.5, SensorId: Range), 2.3);
        fixture.Reconfigure(Range);
        fixture.Runner.Update(2.4);
        fixture.ExpectTerminal(MotionStatus.Failed);

        fixture.Profile = fixture.Profile with { CanDrive = false, CanTurn = false };
        Require(!fixture.Runner.GetAvailability(MotionKind.DriveFor).Available &&
            !fixture.Runner.GetAvailability(MotionKind.TurnFor).Available &&
            fixture.Runner.GetAvailability(MotionKind.Wait).Available,
            "Discovery should respect a drive profile's installed motion capabilities.");
        Godot.GD.Print("PASS discovery, validation, and pending, saturated, stale, changed, and unavailable sensors.");
    }

    private static void CheckBlockedAndTimedOut()
    {
        var fixture = new Fixture();
        fixture.Add(Left, SensorKind.Encoder, new EncoderMeasurement(0, SensorStatus.Valid, 0, 0, null), ticks: 1000);
        fixture.Add(Right, SensorKind.Encoder, new EncoderMeasurement(0, SensorStatus.Valid, 0, 0, null), ticks: 1000);
        fixture.Start(new(MotionKind.DriveDistance, Target: 0.9, Power: 0.7, NoProgressTimeout: 0.4));
        for (int step = 1; step <= 6 && fixture.Runner.IsActive; step++)
        {
            double time = step * 0.1;
            fixture.SetReading(Left, new EncoderMeasurement(time, SensorStatus.Valid, 0, 0, null));
            fixture.SetReading(Right, new EncoderMeasurement(time, SensorStatus.Valid, 0, 0, null));
            fixture.Runner.Update(time);
        }

        fixture.ExpectTerminal(MotionStatus.Blocked);
        fixture.Add(Gyro, SensorKind.Gyroscope, new GyroscopeMeasurement(1, SensorStatus.Valid, 0));
        fixture.Start(new(MotionKind.TurnAngle, Target: 0.9, Power: 0.6, NoProgressTimeout: 0.4), 1);
        for (int step = 1; step <= 6 && fixture.Runner.IsActive; step++)
        {
            double time = 1 + step * 0.1;
            fixture.SetReading(Gyro, new GyroscopeMeasurement(time, SensorStatus.Valid, 0));
            fixture.Runner.Update(time);
        }

        fixture.ExpectTerminal(MotionStatus.Blocked);
        fixture.Add(Contact, SensorKind.Contact, new ContactMeasurement(2, SensorStatus.Valid, false));
        fixture.Start(new(MotionKind.DriveUntilContact, Power: 0.3, Timeout: 0.4, SensorId: Contact), 2);
        for (int step = 1; step <= 5 && fixture.Runner.IsActive; step++)
        {
            double time = 2 + step * 0.1;
            fixture.SetReading(Contact, new ContactMeasurement(time, SensorStatus.Valid, false));
            fixture.Runner.Update(time);
        }

        fixture.ExpectTerminal(MotionStatus.TimedOut);
        Godot.GD.Print("PASS separate no-progress and operation deadline results.");
    }

    private sealed class Fixture : IDriveCommands, IRobotSensors
    {
        private readonly Dictionary<string, FirmwareSensorInfo> _sensors = new();
        private readonly Dictionary<string, SensorMeasurement> _readings = new();

        internal Fixture()
        {
            Runner = new MotionRunner(this, this, () => Profile,
                id => _sensors.TryGetValue(id, out var info) ? info : null);
        }

        internal MotionDriveProfile Profile { get; set; } = new(true, true, 1 / Math.PI, 2, Left, Right, Gyro);
        internal MotionRunner Runner { get; }
        internal float CommandLeft { get; private set; }
        internal float CommandRight { get; private set; }

        public IReadOnlyList<SensorDescriptor> AvailableSensors => _sensors.Values
            .Select(info => new SensorDescriptor(info.Id, info.Kind)).ToArray();

        public SensorMeasurement? ReadLatest(string id) =>
            _sensors.ContainsKey(id) && _readings.TryGetValue(id, out var sample) ? sample : null;

        public void SetMotorPowers(float left, float right)
        {
            CommandLeft = left;
            CommandRight = right;
        }

        internal void Add(string id, SensorKind kind, SensorMeasurement reading, int ticks = 0)
        {
            _sensors.Add(id, new FirmwareSensorInfo(id, kind, 10, ticks));
            SetReading(id, reading);
        }

        internal void SetReading(string id, SensorMeasurement reading) => _readings[id] = reading;

        internal void Disable(string id) => _sensors.Remove(id);

        internal void Reconfigure(string id) => _sensors[id] = _sensors[id] with { Revision = 1 };

        internal void Start(MotionRequest request, double now = 0) =>
            Require(Runner.TryStart(request, now, out var rejection), $"{request.Kind} was rejected. {rejection}");

        internal void ExpectTerminal(MotionStatus status)
        {
            Require(!Runner.IsActive && Runner.Result.Status == status,
                $"Expected firmware {status}, got {Runner.Result.Status}. {Runner.Result.Reason}");
            ExpectCommand(0, 0);
        }

        internal void ExpectCommand(float left, float right) =>
            Require(Near(CommandLeft, left) && Near(CommandRight, right),
                $"Expected motor powers {left:F2}/{right:F2}, got {CommandLeft:F2}/{CommandRight:F2}.");
    }
}


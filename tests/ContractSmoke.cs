using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ProjectActuate.RobotApi;
using static ProjectActuate.ContractTests.RobotContractChecks;

namespace ProjectActuate;

public partial class ContractSmoke : Node
{
    private const string LeftEncoder = "encoder.left";
    private const string Gyro = "gyro.yaw";
    private const string FrontRange = "distance.front";
    private const string RearRange = "distance.rear";
    private const string FrontContact = "contact.front";

    private Arena _arena = null!;
    private RigidBody3D _body = null!;
    private RigidBody3D _crate = null!;
    private StaticBody3D _southWall = null!;
    private Vector3 _spawn;

    private IRobot Robot => _arena.Robot;

    public override async void _Ready()
    {
        try
        {
            _arena = GetNode<Arena>("Arena");
            _arena.KeyboardControlEnabled = false;
            _body = _arena.GetNode<RigidBody3D>("Robot");
            _crate = _arena.GetNode<RigidBody3D>("Crate");
            _southWall = _arena.GetNode<StaticBody3D>("SouthWall");
            _spawn = _body.GlobalPosition;

            CheckInjectedMeasurementFailures();
            CheckCatalogBeforeFirstTick();
            await ProjectActuate.ContractTests.RobotContractChecks.Run(Robot,
                seconds => WaitForTicks((int)Math.Ceiling(seconds * 60)));
            GD.Print("PASS shared fake/simulator robot contract conformance.");
            await CheckSensorReadingsAndAvailability();
            await CheckMotions();
            await CheckWallResponse();
            await CheckPowerOwnershipAndReset();
            CheckBoundedHistory(Robot);
            GD.Print("PASS bounded operation history and ordered cursor replay on the simulator adapter.");
            GD.Print("Robot contract smoke test passed.");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PushError($"Robot contract smoke test failed: {exception.Message}");
            GetTree().Quit(1);
        }
    }

    private static void CheckInjectedMeasurementFailures()
    {
        var config = new EncoderConfiguration(LeftEncoder, true, 30, 360);
        var source = new TestSensorSource();
        IRobot adapter = new VirtualRobotAdapter(() => 2, () => [config], source,
            () => new MotionDriveProfile(true, true, 0.36, 1, LeftEncoder, "encoder.right", Gyro),
            (_, _) => throw new InvalidOperationException("Reading a sensor must not evaluate motion availability."),
            (MotionRequest _, out string _) => throw new InvalidOperationException("Reading a sensor must not start a motion."),
            () => throw new InvalidOperationException("Reading a sensor must not access the motion runner."),
            () => throw new InvalidOperationException("Reading a sensor must not cancel a motion."),
            (_, _) => throw new InvalidOperationException("Reading a sensor must not set motor power."));

        source.Reading = new EncoderMeasurement(1, SensorStatus.Valid, 12, 4, 0.3);
        var stale = adapter.ReadSensor(LeftEncoder);
        Require(stale.Status == RobotMeasurementStatus.Stale && stale.Values.Count == 0 &&
            stale.SampledAt == new RobotTime(0, 1),
            "Stale samples should be withheld while preserving their last valid timestamp.");

        source.Reading = new EncoderMeasurement(2.1, SensorStatus.Valid, 12, 4, 0.3);
        var future = adapter.ReadSensor(LeftEncoder);
        Require(future.Status == RobotMeasurementStatus.Invalid && future.Values.Count == 0 && future.SampledAt is null,
            "An inconsistent timestamp should expose neither a sample nor a value.");

        source.Reading = new EncoderMeasurement(2, SensorStatus.Valid, 12, 4, double.NaN);
        var malformed = adapter.ReadSensor(LeftEncoder);
        Require(malformed.Status == RobotMeasurementStatus.Invalid && malformed.Values.Count == 0,
            "An invalid encoder payload must not cross the robot contract.");
        GD.Print("PASS adapter stale, inconsistent-time, and malformed measurement handling.");
    }

    private sealed class TestSensorSource : IRobotSensors
    {
        public IReadOnlyList<SensorDescriptor> AvailableSensors { get; } = [new(LeftEncoder, SensorKind.Encoder)];
        internal SensorMeasurement? Reading { get; set; }
        public SensorMeasurement? ReadLatest(string id) => id == LeftEncoder ? Reading : null;
    }

    private void CheckCatalogBeforeFirstTick()
    {
        string[] required =
        [
            RobotIds.DriveFor, RobotIds.TurnFor, RobotIds.DriveDistance, RobotIds.TurnAngle,
            RobotIds.DriveUntilDistance, RobotIds.DriveUntilContact, RobotIds.Wait, RobotIds.Stop, RobotIds.SetMotorPower,
        ];
        Require(Robot.Identity.Id == "actuate.reference.virtual" &&
            Robot.Identity.ContractVersion == new ContractVersion(1, 0) &&
            required.All(id => Robot.Capabilities.Any(capability => capability.Id == id && capability.Availability.Available)) &&
            Robot.Components.Any(component => component.Id == "motor.left" && component.Kind == RobotIds.Motor),
            "The reference robot should expose its version, motors, and stable command IDs.");
        Require(Robot.Capabilities.Single(capability => capability.Id == RobotIds.DriveDistance).RequiredBindings
            .Any(binding => binding.ComponentId == LeftEncoder),
            "Measured drive should describe its required encoder component.");
        var pending = Robot.ReadSensor(LeftEncoder);
        Require(pending.Status == RobotMeasurementStatus.Pending && pending.SampledAt is null &&
            pending.Values.Count == 0,
            "An encoder without a sample should report Pending with no invented payload or time.");
    }

    private async Task CheckSensorReadingsAndAvailability()
    {
        var encoder = Robot.ReadSensor(LeftEncoder);
        var gyro = Robot.ReadSensor(Gyro);
        var range = Robot.ReadSensor(FrontRange);
        var contact = Robot.ReadSensor(FrontContact);
        Require(encoder.Status == RobotMeasurementStatus.Valid && encoder.SampledAt is { } time &&
            time.Epoch == Robot.Time.Epoch && time.Seconds > 0 && time.Seconds <= Robot.Time.Seconds &&
            encoder.Values.Keys.All(key => key is "ticks" or "delta_ticks" or "angular_velocity_rad_s") &&
            encoder.Values["ticks"].Kind == RobotValueKind.Integer &&
            encoder.Values["delta_ticks"].Integer == 0 &&
            gyro.Values["angular_velocity_rad_s"].Kind == RobotValueKind.Number &&
            range.Values["distance_m"].Number is > 2.8 and < 3 &&
            contact.Values["pressed"].Boolean == false,
            "Robot-facing sensor samples should expose bounded, typed values in the current clock epoch.");

        Require(Robot.ReadSensor("motor.left").Status == RobotMeasurementStatus.Unavailable,
            "A motor channel must not expose internal motor telemetry as a sensor.");
        var unknown = Robot.ReadSensor("test.unknown_sensor");
        Require(unknown.Status == RobotMeasurementStatus.Unavailable && unknown.SampledAt is null && unknown.Values.Count == 0,
            "An unknown sensor should be unavailable without a measurement payload.");

        var front = SensorConfiguration<DistanceConfiguration>(FrontRange);
        _arena.RequestSensorConfiguration(front with { Range = 1 });
        await WaitForTicks(10);
        var noReturn = Robot.ReadSensor(FrontRange);
        Require(noReturn.Status == RobotMeasurementStatus.NoReturn && noReturn.SampledAt is not null &&
            !noReturn.Values.ContainsKey("distance_m"),
            "NoReturn should retain sample time without inventing a distance.");
        _arena.RequestSensorConfiguration(front);

        var left = SensorConfiguration<EncoderConfiguration>(LeftEncoder);
        long cursor = Robot.ReadEvents().LatestSequence;
        _arena.RequestSensorConfiguration(left with { Enabled = false });
        await WaitForTicks(10);
        var unavailable = Robot.ReadSensor(LeftEncoder);
        Require(unavailable.Status == RobotMeasurementStatus.Unavailable &&
            Robot.Components.Any(component => component.Id == LeftEncoder && !component.Availability.Available) &&
            Robot.Capabilities.Any(item => item.Id == RobotIds.DriveDistance && !item.Availability.Available) &&
            Robot.Capabilities.Any(item => item.Id == RobotIds.DriveFor && item.Availability.Available),
            "A disabled installed sensor should remain in inventory and remove its dependent capability.");
        var rejection = Robot.Submit(Command(RobotIds.DriveDistance,
            ("distance_m", RobotValue.FromNumber(0.5)), ("power", RobotValue.FromNumber(0.6))));
        Require(!rejection.Accepted && rejection.OperationId is null && rejection.Code == "unavailable",
            "A command requiring a disabled component should be rejected without an operation ID.");
        Require(Robot.ReadEvents(cursor).Events.Any(item =>
            item.ComponentId == LeftEncoder && item.Kind == "component.availability_changed"),
            "Disabling a sensor should publish its availability event.");

        _arena.RequestSensorConfiguration(left);
        await WaitForTicks(10);
        Require(Robot.ReadSensor(LeftEncoder).Status == RobotMeasurementStatus.Valid &&
            Robot.Capabilities.Single(item => item.Id == RobotIds.DriveDistance).Availability.Available,
            "Re-enabling the encoder should restore measurements and its dependent capability.");

        var yaw = SensorConfiguration<GyroscopeConfiguration>(Gyro);
        _arena.RequestSensorConfiguration(yaw with { Range = 0.05 });
        long turnId = Submit(Robot, Timed(RobotIds.TurnFor, 0.4, 0.85));
        await WaitForTicks(15);
        var saturated = Robot.ReadSensor(Gyro);
        Require(saturated.Status == RobotMeasurementStatus.Saturated &&
            saturated.Values["angular_velocity_rad_s"].Number is > 0.04 and < 0.06,
            "The contract should represent a quantized, saturated gyro value explicitly.");
        Require(Robot.Cancel(turnId).IsValid, "The test turn should still be active.");
        _arena.RequestSensorConfiguration(yaw);
        GD.Print("PASS typed sensors, pending/no-return/saturation, inventory, and capability availability.");
    }

    private async Task CheckMotions()
    {
        await ResetAndSettle();
        await Run(Timed(RobotIds.DriveFor, 0.45, 0.85));
        Require(_spawn.Z - _body.GlobalPosition.Z > 0.15f, "Contract timed drive should advance the chassis.");

        await ResetAndSettle();
        await Run(Timed(RobotIds.TurnFor, 0.45, 0.85));
        Require(_body.GlobalBasis.Z.X > 0.15f && _arena.Displacement < 0.16f,
            "Contract timed turn should rotate left in place.");

        await ResetAndSettle();
        var driven = await Run(Command(RobotIds.DriveDistance,
            ("distance_m", RobotValue.FromNumber(0.7)), ("power", RobotValue.FromNumber(0.6))));
        Require(driven.Estimate is { Unit: "m", Value: >= 0.69 } && _spawn.Z - _body.GlobalPosition.Z > 0.36f,
            "Contract measured drive should expose an encoder estimate in metres.");

        await ResetAndSettle();
        var turned = await Run(Command(RobotIds.TurnAngle,
            ("angle_rad", RobotValue.FromNumber(-0.75)), ("power", RobotValue.FromNumber(0.65))));
        Require(turned.Estimate is { Unit: "rad", Value: <= -0.74 } && _body.GlobalBasis.Z.X < -0.4f,
            "Contract measured turn should expose the signed gyro estimate in radians.");

        await ResetAndSettle();
        var badBinding = Robot.Submit(Command(RobotIds.DriveUntilContact, ("sensor", RobotValue.FromText(FrontRange)),
            ("power", RobotValue.FromNumber(0.65))));
        Require(!badBinding.Accepted && badBinding.OperationId is null,
            "A range component should not satisfy a bumper binding.");
        await Run(Command(RobotIds.DriveUntilDistance, ("threshold_m", RobotValue.FromNumber(0.85)),
            ("sensor", RobotValue.FromText(FrontRange)), ("power", RobotValue.FromNumber(0.65))));
        var range = Robot.ReadSensor(FrontRange);
        Require(range.Values["distance_m"].Number is <= 0.86 && Robot.ReadSensor(FrontContact).Values["pressed"].Boolean == false,
            "Contract distance trigger should complete before hitting the crate.");

        await ResetAndSettle();
        await Run(Command(RobotIds.DriveUntilContact, ("sensor", RobotValue.FromText(FrontContact)),
            ("power", RobotValue.FromNumber(0.65))));
        Require(Robot.ReadSensor(FrontContact).Values["pressed"].Boolean == true && _body.GetCollidingBodies().Contains(_crate),
            "Contract contact trigger should complete at the crate.");

        await ResetAndSettle();
        var timedOut = await Run(Command(RobotIds.DriveUntilDistance, ("threshold_m", RobotValue.FromNumber(0.1)),
            ("sensor", RobotValue.FromText(RearRange)), ("power", RobotValue.FromNumber(0.35)),
            ("timeout_s", RobotValue.FromNumber(0.4))), RobotOperationStatus.TimedOut);
        Require(timedOut.Code == "timed_out", "An unmatched range should preserve its timeout result code.");
        GD.Print($"PASS Jolt motion dispatch through stable IDs. Estimates {driven.Estimate!.Value:F2} m / {turned.Estimate!.Value:F2} rad.");
    }

    private async Task CheckWallResponse()
    {
        await ApproachSouthWall(DriveParameters.Default with { MotorTorque = 4f, LongitudinalTraction = 0.15f });
        Vector3 slipStart = _body.GlobalPosition;
        var slipped = await Run(Command(RobotIds.DriveDistance, ("distance_m", RobotValue.FromNumber(-0.5)),
            ("power", RobotValue.FromNumber(1)), ("timeout_s", RobotValue.FromNumber(4)),
            ("no_progress_s", RobotValue.FromNumber(1.2))));
        float chassisTravel = _body.GlobalPosition.DistanceTo(slipStart);
        Require(slipped.Estimate is { Unit: "m", Value: <= -0.49 } && chassisTravel < 0.12f,
            "The contract should report encoder completion while the slipping chassis remains obstructed.");

        await ApproachSouthWall(DriveParameters.Default with { MotorTorque = 0.65f, LongitudinalTraction = 1.2f });
        var stalled = await Run(Command(RobotIds.DriveDistance, ("distance_m", RobotValue.FromNumber(-1)),
            ("power", RobotValue.FromNumber(1)), ("timeout_s", RobotValue.FromNumber(4)),
            ("no_progress_s", RobotValue.FromNumber(1.2))), RobotOperationStatus.Blocked);
        Require(stalled.Code == "blocked" && stalled.Estimate is { Unit: "m", Value: > -0.2 and <= 0 },
            "The contract should preserve Blocked and its limited encoder estimate.");
        GD.Print($"PASS contract slip/stall. Slip estimate {slipped.Estimate!.Value:F2} m with {chassisTravel:F3} m chassis travel.");
    }

    private async Task CheckPowerOwnershipAndReset()
    {
        await ResetAndSettle();
        long left = Submit(Robot, Motor("motor.left", 0.35));
        long right = Submit(Robot, Motor("motor.right", -0.25));
        await WaitForTicks(5);
        Require(right > left && Operation(Robot, right).Status == RobotOperationStatus.Completed &&
            _arena.Motors.Left.Command > 0.3f && _arena.Motors.Right.Command < -0.2f,
            "Direct motor commands should preserve the independently set power on the other motor.");

        long active = Submit(Robot, Timed(RobotIds.DriveFor, 2, 0.5));
        var busy = Robot.Submit(Motor("motor.right", 1));
        Require(!busy.Accepted && busy.OperationId is null && busy.Code == "busy" && Robot.ActiveOperation?.Id == active,
            "Direct motor control must respect active firmware ownership.");
        long stop = Submit(Robot, Command(RobotIds.Stop));
        Require(stop > active && Operation(Robot, active) is { Status: RobotOperationStatus.Cancelled, Code: "stopped" } &&
            Operation(Robot, stop).Status == RobotOperationStatus.Completed && Robot.ActiveOperation is null,
            "Stop should retain a separate terminal operation and cancel the previous owner.");
        RequireNeutral();

        _arena.KeyboardControlEnabled = true;
        await WaitForTicks(4);
        long manual = Submit(Robot, Timed(RobotIds.DriveFor, 2, 0.5));
        SendKey(Key.A, true);
        try
        {
            await WaitForTicks(3);
            Require(Operation(Robot, manual) is { Status: RobotOperationStatus.Cancelled, Code: "manual_override" } &&
                _arena.Motors.Left.Command < -0.25f && _arena.Motors.Right.Command > 0.25f,
                "Manual takeover should retain a contract terminal result while releasing ownership to the operator.");
        }
        finally
        {
            SendKey(Key.A, false);
        }

        _arena.KeyboardControlEnabled = false;
        long beforeReset = Submit(Robot, Timed(RobotIds.DriveFor, 2, 0.7));
        await WaitForTicks(12);
        RobotTime previousTime = Robot.Time;
        long cursor = Robot.ReadEvents().LatestSequence;
        await ResetAndSettle();
        Require(Robot.Time.Epoch > previousTime.Epoch && Robot.Time.Seconds < 0.4 &&
            Operation(Robot, beforeReset) is { Status: RobotOperationStatus.Cancelled, Code: "reset" } &&
            Robot.ActiveOperation is null && _body.GlobalPosition.DistanceTo(_spawn) < 0.08f &&
            Robot.ReadSensor(LeftEncoder).SampledAt?.Epoch == Robot.Time.Epoch,
            "Reset should start a fresh measurement clock epoch and retain the prior operation's cancellation.");
        var events = Robot.ReadEvents(cursor);
        Require(events.Events.Any(item => item.Kind == "robot.reset" && item.Time.Epoch == Robot.Time.Epoch) &&
            events.Events.Any(item => item.Kind == "operation.terminal" && item.OperationId == beforeReset && item.Code == "reset"),
            "The reset event and terminal operation should be independently observable.");
        long afterReset = Submit(Robot, Command(RobotIds.Stop));
        Require(afterReset > beforeReset, "Operation IDs should stay monotonic across clock resets.");
        RequireNeutral();
        GD.Print("PASS direct power, busy rejection, Stop, manual takeover, and reset across epochs.");
    }

    private async Task ApproachSouthWall(DriveParameters parameters)
    {
        await ResetAndSettle(parameters);
        Submit(Robot, Motor("motor.left", -1));
        Submit(Robot, Motor("motor.right", -1));
        for (int tick = 0; tick < 270 && !_body.GetCollidingBodies().Contains(_southWall); tick++)
        {
            await WaitForTicks(1);
        }

        await WaitForTicks(45);
        Require(_body.GetCollidingBodies().Contains(_southWall) && Math.Abs(_body.LinearVelocity.Z) < 0.2,
            "The chassis should settle against the south wall under contract direct power.");
    }

    private async Task<RobotOperation> Run(RobotCommand command, RobotOperationStatus expected = RobotOperationStatus.Completed)
    {
        long id = Submit(Robot, command);
        RobotOperation operation = Operation(Robot, id);
        for (int tick = 0; tick < 420 && operation.Status == RobotOperationStatus.Running; tick++)
        {
            await WaitForTicks(1);
            operation = Operation(Robot, id);
        }

        Require(operation.Status == expected && Robot.ActiveOperation is null,
            $"{command.Id} expected {expected}, got {operation.Status}. {operation.Code}: {operation.Message}");
        RequireNeutral();
        return operation;
    }

    private void RequireNeutral() =>
        Require(_arena.Motors.Left.Command == 0 && _arena.Motors.Right.Command == 0,
            "Both motors should be neutral on terminal firmware output.");

    private T SensorConfiguration<T>(string id) where T : SensorConfiguration =>
        (T)_arena.SensorConfigurations.Single(configuration => configuration.Id == id);

    private static RobotCommand Timed(string id, double duration, double power) =>
        Command(id, ("duration_s", RobotValue.FromNumber(duration)), ("power", RobotValue.FromNumber(power)));

    private static RobotCommand Motor(string id, double power) =>
        Command(RobotIds.SetMotorPower, ("motor", RobotValue.FromText(id)), ("power", RobotValue.FromNumber(power)));

    private async Task ResetAndSettle(DriveParameters? parameters = null)
    {
        _arena.RequestReset(parameters ?? DriveParameters.Default);
        await WaitForTicks(20);
    }

    private async Task WaitForTicks(int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey
        {
            Keycode = key,
            PhysicalKeycode = key,
            Pressed = pressed,
        };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }
}

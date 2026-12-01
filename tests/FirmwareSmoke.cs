using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using static ProjectActuate.SensorBankChecks;

namespace ProjectActuate;

public partial class FirmwareSmoke : Node
{
    private const string LeftEncoder = "encoder.left";
    private const string FrontRange = "distance.front";
    private const string RearRange = "distance.rear";
    private const string FrontContact = "contact.front";

    private Arena _arena = null!;
    private RigidBody3D _robot = null!;
    private RigidBody3D _crate = null!;
    private StaticBody3D _southWall = null!;
    private Vector3 _spawn;

    public override async void _Ready()
    {
        try
        {
            MotionRunnerChecks.Run();
            _arena = GetNode<Arena>("Arena");
            _arena.KeyboardControlEnabled = false;
            _robot = _arena.GetNode<RigidBody3D>("Robot");
            _crate = _arena.GetNode<RigidBody3D>("Crate");
            _southWall = _arena.GetNode<StaticBody3D>("SouthWall");
            _spawn = _robot.GlobalPosition;

            await CheckTimedMovement();
            await CheckMeasuredMovement();
            await CheckDistanceAndContact();
            await CheckSlipAndStall();
            await CheckSensorLossAndTimeout();
            await CheckManualAndLifecycle();
            GD.Print("Firmware smoke test passed.");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PushError($"Firmware smoke test failed: {exception.Message}");
            GetTree().Quit(1);
        }
    }

    private async Task CheckTimedMovement()
    {
        await ResetAndSettle();
        await Run(new(MotionKind.DriveFor, Target: 0.45, Power: 0.85));
        float forwardTravel = _spawn.Z - _robot.GlobalPosition.Z;
        Require(forwardTravel > 0.15f, $"Timed forward drive should advance the chassis. Travel={forwardTravel:F2} m.");

        await ResetAndSettle();
        await Run(new(MotionKind.DriveFor, Target: 0.45, Power: -0.85));
        float reverseTravel = _robot.GlobalPosition.Z - _spawn.Z;
        Require(reverseTravel > 0.15f, $"Timed reverse drive should move away from the crate. Travel={reverseTravel:F2} m.");

        await ResetAndSettle();
        await Run(new(MotionKind.TurnFor, Target: 0.45, Power: 0.85));
        Require(_robot.GlobalBasis.Z.X > 0.15f && _arena.Displacement < 0.16f,
            "Timed left turn should rotate the chassis in place.");
        GD.Print($"PASS Jolt timed forward, reverse, and turn. Forward/reverse travel {forwardTravel:F2}/{reverseTravel:F2} m.");
    }

    private async Task CheckMeasuredMovement()
    {
        await ResetAndSettle();
        var driven = await Run(new(MotionKind.DriveDistance, Target: 0.7, Power: 0.6));
        float travel = _spawn.Z - _robot.GlobalPosition.Z;
        Require(driven.Estimate is { } metres && metres >= 0.69 && travel > 0.36f && travel < 1f,
            $"Ordinary encoder drive should estimate progress and move the chassis. Estimate={driven.Estimate}, travel={travel:F2} m.");

        await ResetAndSettle();
        var turned = await Run(new(MotionKind.TurnAngle, Target: -0.75, Power: 0.65));
        Require(turned.Estimate is { } angle && angle <= -0.74 &&
            _robot.GlobalBasis.Z.X < -0.4f && _arena.Displacement < 0.18f,
            $"Gyro turn should reach a negative angle and rotate right. Estimate={turned.Estimate}, facing={-_robot.GlobalBasis.Z}.");
        GD.Print($"PASS Jolt encoder distance and gyro angle. Estimates {driven.Estimate:F2} m / {turned.Estimate:F2} rad.");
    }

    private async Task CheckDistanceAndContact()
    {
        await ResetAndSettle();
        await Run(new(MotionKind.DriveUntilDistance, Target: 0.85, Power: 0.65, SensorId: FrontRange));
        var distance = Read<DistanceMeasurement>(_arena.Sensors, FrontRange);
        Require(distance.Status == SensorStatus.Valid && distance.Distance is { } metres && metres <= 0.86 &&
            !Read<ContactMeasurement>(_arena.Sensors, FrontContact).Pressed,
            $"Distance threshold should stop before physical contact. Range={distance.Distance:F2} m.");

        await ResetAndSettle();
        await Run(new(MotionKind.DriveUntilContact, Power: 0.65, SensorId: FrontContact));
        Require(Read<ContactMeasurement>(_arena.Sensors, FrontContact).Pressed &&
            _robot.GetCollidingBodies().Contains(_crate),
            "The front contact operation should stop on bumper contact with the crate.");
        GD.Print($"PASS Jolt range threshold at {distance.Distance:F2} m and front bumper trigger.");
    }

    private async Task CheckSlipAndStall()
    {
        var slip = DriveParameters.Default with { MotorTorque = 4f, LongitudinalTraction = 0.15f };
        await DriveIntoSouthWall(slip);
        Vector3 slipStart = _robot.GlobalPosition;
        var slipped = await Run(new(MotionKind.DriveDistance, Target: -0.5, Power: 1, Timeout: 4, NoProgressTimeout: 1.2));
        float slipTravel = _robot.GlobalPosition.DistanceTo(slipStart);
        Require(slipped.Estimate is { } measuredDistance && measuredDistance <= -0.49 && slipTravel < 0.12f,
            $"Slipping encoders should still complete a measured reverse with little chassis travel. Estimate={slipped.Estimate}, travel={slipTravel:F2} m.");

        var stall = DriveParameters.Default with { MotorTorque = 0.65f, LongitudinalTraction = 1.2f };
        await DriveIntoSouthWall(stall);
        Vector3 stallStart = _robot.GlobalPosition;
        var blocked = await Run(new(MotionKind.DriveDistance, Target: -1, Power: 1, Timeout: 4, NoProgressTimeout: 1.2),
            expected: MotionStatus.Blocked);
        float stallTravel = _robot.GlobalPosition.DistanceTo(stallStart);
        Require(blocked.Estimate is { } estimate && Math.Abs(estimate) < 0.2 && stallTravel < 0.12f,
            $"A stalled drive should report inadequate encoder progress. Estimate={blocked.Estimate}, travel={stallTravel:F2} m.");
        GD.Print($"PASS Jolt wall slip completed at {slipped.Estimate:F2} m with {slipTravel:F3} m of chassis displacement; stall blocked at {blocked.Estimate:F2} m.");
    }

    private async Task CheckSensorLossAndTimeout()
    {
        await ResetAndSettle();
        var left = (EncoderConfiguration)_arena.SensorConfigurations.Single(configuration => configuration.Id == LeftEncoder);
        Start(new(MotionKind.DriveDistance, Target: 1, Power: 0.65));
        _arena.RequestSensorConfiguration(left with { Enabled = false });
        await Finish(MotionStatus.Failed);
        Require(!_arena.GetFirmwareAvailability(MotionKind.DriveDistance).Available &&
            _arena.GetFirmwareAvailability(MotionKind.DriveFor).Available,
            "Losing an encoder should disable measured drive while keeping timed drive available.");
        Require(!_arena.TryStartFirmware(new(MotionKind.DriveDistance, Target: 1, Power: 0.65), out _),
            "An encoder-driven operation should reject start when its encoder is disabled.");
        await Run(new(MotionKind.DriveFor, Target: 0.15, Power: 0.5));

        _arena.RequestSensorConfiguration(left);
        await ResetAndSettle();
        var timedOut = await Run(new(MotionKind.DriveUntilDistance, Target: 0.1, Power: 0.35, Timeout: 0.4, SensorId: RearRange),
            expected: MotionStatus.TimedOut);
        Require(timedOut.Elapsed >= 0.39 && _arena.GetFirmwareAvailability(MotionKind.DriveDistance).Available,
            "A valid out-of-threshold range must time out, and re-enabling the encoder should restore measured drive.");
        GD.Print($"PASS Jolt sensor disable/re-enable and independent operation timeout at {timedOut.Elapsed:F2} s.");
    }

    private async Task CheckManualAndLifecycle()
    {
        await ResetAndSettle();
        Start(new(MotionKind.DriveFor, Target: 2, Power: 0.5));
        await WaitForTicks(4);
        Require(!_arena.TryStartFirmware(new(MotionKind.TurnFor, Target: 1, Power: 0.5), out var conflict) &&
            !string.IsNullOrWhiteSpace(conflict),
            "A second operation should not replace the first.");
        _arena.Motors.SetMotorPowers(-1, -1);
        Require(_arena.Motors.Left.Command > 0 && _arena.Motors.Right.Command > 0,
            "An external drive writer should not replace the active firmware command.");
        _arena.CancelFirmware();
        await Finish(MotionStatus.Cancelled);

        _arena.Motors.SetMotorPowers(1, -1);
        Start(new(MotionKind.Wait, Target: 0.2));
        await WaitForTicks(4);
        Require(_arena.FirmwareResult.Status == MotionStatus.Running, "Wait must remain active before its duration.");
        RequireNeutral();
        await Finish(MotionStatus.Completed);

        _arena.KeyboardControlEnabled = true;
        Start(new(MotionKind.DriveFor, Target: 2, Power: 0.5));
        await WaitForTicks(4);
        SendKey(Key.A, true);
        try
        {
            await WaitForTicks(3);
            Require(_arena.FirmwareResult.Status == MotionStatus.Cancelled &&
                _arena.Motors.Left.Command < -0.25f && _arena.Motors.Right.Command > 0.25f,
                "Nonzero keyboard input should cancel firmware and own the motors immediately.");

            _arena.StopFirmware();
            await WaitForTicks(3);
            RequireNeutral();
        }
        finally
        {
            SendKey(Key.A, false);
        }

        await WaitForTicks(3);
        SendKey(Key.A, true);
        try
        {
            await WaitForTicks(3);
            Require(_arena.Motors.Left.Command < -0.25f && _arena.Motors.Right.Command > 0.25f,
                "A fresh key press after neutral should restore normal keyboard control.");
        }
        finally
        {
            SendKey(Key.A, false);
        }

        _arena.KeyboardControlEnabled = false;
        Start(new(MotionKind.DriveFor, Target: 2, Power: 0.7));
        await WaitForTicks(5);
        _arena.StopFirmware();
        await WaitForTicks(3);
        var stopped = _arena.FirmwareResult;
        Require(stopped.Status == MotionStatus.Cancelled ||
            stopped.Status == MotionStatus.Completed && stopped.Kind == MotionKind.Stop,
            $"Stop should terminate active firmware, got {stopped.Status}.");
        RequireNeutral();

        Start(new(MotionKind.DriveFor, Target: 2, Power: 0.7));
        await WaitForTicks(15);
        _arena.RequestReset();
        await WaitForTicks(8);
        var reset = _arena.FirmwareResult;
        Require(reset.Status == MotionStatus.Idle && reset.Kind is null && Near(reset.Elapsed, 0) &&
            _robot.GlobalPosition.DistanceTo(_spawn) < 0.08f &&
            Math.Abs(_arena.Motors.Left.ShaftRotation) < 0.1,
            "Arena reset should clear firmware, chassis, and shaft state.");
        RequireNeutral();
        GD.Print("PASS Jolt command ownership, cancel, wait, manual takeover, stop, and reset.");
    }

    private async Task DriveIntoSouthWall(DriveParameters parameters)
    {
        await ResetAndSettle(parameters);
        _arena.Motors.SetMotorPowers(-1, -1);
        for (int tick = 0; tick < 270 && !_robot.GetCollidingBodies().Contains(_southWall); tick++)
        {
            await WaitForTicks(1);
        }

        await WaitForTicks(45);
        Require(_robot.GetCollidingBodies().Contains(_southWall) && Math.Abs(_robot.LinearVelocity.Z) < 0.2,
            "Reference preset should settle against the south wall.");
    }

    private void Start(MotionRequest request) =>
        Require(_arena.TryStartFirmware(request, out var rejection), $"{request.Kind} was rejected. {rejection}");

    private async Task<MotionResult> Run(MotionRequest request, MotionStatus expected = MotionStatus.Completed)
    {
        Start(request);
        return await Finish(expected);
    }

    private async Task<MotionResult> Finish(MotionStatus expected)
    {
        for (int tick = 0; tick < 420 && _arena.FirmwareResult.Status == MotionStatus.Running; tick++)
        {
            await WaitForTicks(1);
        }

        var result = _arena.FirmwareResult;
        Require(result.Status == expected,
            $"{result.Kind} expected {expected}, got {result.Status}. {result.Reason} Estimate={result.Estimate}.");
        RequireNeutral();
        return result;
    }

    private void RequireNeutral() =>
        Require(_arena.Motors.Left.Command == 0 && _arena.Motors.Right.Command == 0,
            "Firmware should release both motors to neutral.");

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


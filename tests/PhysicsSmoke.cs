using Godot;
using System;
using System.Threading.Tasks;

namespace ProjectActuate;

public partial class PhysicsSmoke : Node
{
    private Arena _arena = null!;
    private RigidBody3D _robot = null!;
    private RigidBody3D _crate = null!;
    private Vector3 _robotSpawn;
    private Vector3 _crateSpawn;
    private bool _touchedCrate;
    private bool _touchedSouthWall;

    private IMotorHardware Motors => _arena.Motors;

    public override async void _Ready()
    {
        try
        {
            _arena = GetNode<Arena>("Arena");
            _robot = _arena.GetNode<RigidBody3D>("Robot");
            _crate = _arena.GetNode<RigidBody3D>("Crate");
            _robotSpawn = _robot.GlobalPosition;
            _crateSpawn = _crate.GlobalPosition;
            var southWall = _arena.GetNode<StaticBody3D>("SouthWall");
            _robot.BodyEntered += body =>
            {
                _touchedCrate |= body == _crate;
                _touchedSouthWall |= body == southWall;
            };
            _arena.KeyboardControlEnabled = false;

            string backend = _robot.GetWorld3D().DirectSpaceState.GetClass();
            Require(backend == "JoltPhysicsDirectSpaceState3D", $"Expected Jolt physics, got {backend}.");
            await CheckStraightDriveAndCrate();
            await CheckReverseBrakeAndReset();
            await CheckDifferentialDrive();
            await CheckNoLoadSpeed();
            await CheckLightChassis();
            await CheckLateralTraction();
            await CheckBlockedDrive();
            await CheckKeyboardControl();

            GD.Print("Physics smoke test passed.");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PushError($"Physics smoke test failed: {exception.Message}");
            GetTree().Quit(1);
        }
    }

    private async Task CheckStraightDriveAndCrate()
    {
        await ResetAndSettle();
        Require(_robot.GlobalPosition.DistanceTo(_robotSpawn) < 0.06f &&
            _crate.GlobalPosition.DistanceTo(_crateSpawn) < 0.06f &&
            _robot.LinearVelocity.Length() < 0.08f && _crate.LinearVelocity.Length() < 0.08f,
            "The robot and crate should settle on the floor.");

        Motors.SetMotorPowers(1f, 1f);
        await WaitForTicks(45);
        Vector3 movement = _robot.GlobalPosition - _robotSpawn;
        Require(movement.Z < -0.5f && MathF.Abs(movement.X) < 0.14f &&
            MathF.Abs(_robot.GlobalBasis.Z.X) < 0.15f,
            $"Equal positive commands should drive straight. Movement={movement}, facing={-_robot.GlobalBasis.Z}.");
        Require(Motors.Left.ShaftRotation > 1 && Motors.Right.ShaftRotation > 1,
            "Both shafts should accumulate positive rotation while driving forward.");

        await WaitForTicks(130);
        float crateTravel = _crateSpawn.Z - _crate.GlobalPosition.Z;
        Require(_touchedCrate && crateTravel > 0.7f && _arena.TravelledDistance > 3f,
            $"The robot should contact and push the crate. Contact={_touchedCrate}, crate travel={crateTravel:F2} m.");
        GD.Print($"PASS straight drive and crate push: crate travel {crateTravel:F2} m.");
    }

    private async Task CheckReverseBrakeAndReset()
    {
        await ResetAndSettle();
        Motors.SetMotorPowers(-1f, -1f);
        await WaitForTicks(28);
        float reverseSpeed = _robot.LinearVelocity.Z;
        float shaftSpeed = MathF.Abs(Motors.Left.AngularVelocity);
        Require(_robot.GlobalPosition.Z > _robotSpawn.Z + 0.15f && reverseSpeed > 0.5f &&
            Motors.Left.AngularVelocity < -1f && Motors.Right.ShaftRotation < -1,
            $"Equal negative commands should reverse the robot and shafts. Chassis speed={reverseSpeed:F2} m/s.");

        Motors.SetMotorPowers(0f, 0f);
        await WaitForTicks(32);
        Require(!_touchedSouthWall && MathF.Abs(_robot.LinearVelocity.Z) < reverseSpeed * 0.5f &&
            MathF.Abs(Motors.Left.AngularVelocity) < shaftSpeed * 0.5f,
            $"Neutral should brake before a wall collision. Chassis speed={_robot.LinearVelocity.Z:F2} m/s.");

        await ResetAndSettle();
        Require(_robot.GlobalPosition.DistanceTo(_robotSpawn) < 0.06f &&
            _robot.GlobalBasis.Z.DistanceTo(Vector3.Back) < 0.03f &&
            _crate.GlobalPosition.DistanceTo(_crateSpawn) < 0.06f &&
            _crate.GlobalBasis.Z.DistanceTo(Vector3.Back) < 0.03f &&
            _robot.LinearVelocity.Length() < 0.08f && _robot.AngularVelocity.Length() < 0.08f &&
            _crate.LinearVelocity.Length() < 0.08f && _crate.AngularVelocity.Length() < 0.08f &&
            _arena.Displacement < 0.03f && _arena.TravelledDistance < 0.03f &&
            MotorIsReset(Motors.Left) && MotorIsReset(Motors.Right),
            "Reset should restore the spawn poses and clear physical motion, distance, commands, and shaft state.");
        GD.Print("PASS reverse, neutral braking, and physical and motor reset.");
    }

    private async Task CheckDifferentialDrive()
    {
        await ResetAndSettle();
        Motors.SetMotorPowers(-1f, 1f);
        await WaitForTicks(30);
        Require(Motors.Left.Command == -1f && Motors.Right.Command == 1f &&
            Motors.Left.AngularVelocity < -1f && Motors.Right.AngularVelocity > 1f,
            "The motor drivers should retain independent commands and signed shaft speeds.");
        Require(_robot.AngularVelocity.Y > 0.5f && _arena.Displacement < 0.2f,
            $"Opposite commands should rotate left in place. Yaw={_robot.AngularVelocity.Y:F2} rad/s, displacement={_arena.Displacement:F2} m.");

        await ResetAndSettle();
        Motors.SetMotorPowers(0.35f, 1f);
        await WaitForTicks(40);
        Vector3 movement = _robot.GlobalPosition - _robotSpawn;
        Require(Motors.Right.AngularVelocity > Motors.Left.AngularVelocity + 2f &&
            _robot.AngularVelocity.Y > 0.25f && movement.X < -0.1f && movement.Z < -0.15f,
            $"Unequal positive commands should curve left. Movement={movement}, yaw={_robot.AngularVelocity.Y:F2} rad/s.");
        GD.Print("PASS independent shafts, stationary rotation, and curved drive.");
    }

    private async Task CheckNoLoadSpeed()
    {
        var parameters = DriveParameters.Default with
        {
            MotorSpeed = 8f,
            MotorTorque = 1.1f,
            LongitudinalTraction = 0f,
            RollingResistance = 0f
        };
        await ResetAndSettle(parameters);
        Motors.SetMotorPowers(2f, -2f);
        float peakDriveTorque = 0f;
        for (int tick = 0; tick < 100; tick++)
        {
            await WaitForTicks(1);
            peakDriveTorque = MathF.Max(peakDriveTorque, MathF.Max(
                MathF.Abs(_arena.LeftDriveDiagnostics.DriveTorque),
                MathF.Abs(_arena.RightDriveDiagnostics.DriveTorque)));
            Require(MathF.Abs(Motors.Left.AngularVelocity) <= parameters.MotorSpeed * 1.02f &&
                MathF.Abs(Motors.Right.AngularVelocity) <= parameters.MotorSpeed * 1.02f,
                "The free shafts should stay within the configured maximum speed.");
        }

        Require(peakDriveTorque > parameters.MotorTorque * 0.65f &&
            peakDriveTorque < parameters.MotorTorque * 1.02f,
            $"Motors should reach useful torque at startup and respect the torque cap. Peak={peakDriveTorque:F2} N·m.");

        Require(Motors.Left.Command == 1f && Motors.Right.Command == -1f &&
            Motors.Left.AngularVelocity > 7.5f && Motors.Right.AngularVelocity < -7.5f &&
            Motors.Left.ShaftRotation > 8 && Motors.Right.ShaftRotation < -8 &&
            _arena.Displacement < 0.05f,
            "With zero traction the motor drivers should clamp command magnitude, spin the shafts to the configured limits, and leave the chassis still.");
        GD.Print($"PASS command, torque ({peakDriveTorque:F2} N·m peak), and no-load speed limits: {Motors.Left.AngularVelocity:F2} / {Motors.Right.AngularVelocity:F2} rad/s.");
    }

    private async Task CheckLightChassis()
    {
        var parameters = DriveParameters.Default with
        {
            Mass = 0.6f,
            MotorTorque = 5f,
            WheelDiameter = 0.55f,
            WheelSpacing = 0.8f,
        };
        await ResetAndSettle(parameters);
        Require(_arena.Parameters == parameters && MathF.Abs(_robot.Mass - parameters.Mass) < 0.001f,
            "The reset should apply the requested drive parameters and Jolt body mass.");

        Motors.SetMotorPowers(1f, 1f);
        for (int tick = 0; tick < 40; tick++)
        {
            await WaitForTicks(1);
            Require(_robot.GlobalPosition.IsFinite() && _robot.LinearVelocity.IsFinite() &&
                MathF.Abs(_robot.GlobalPosition.Y - _robotSpawn.Y) < 0.08f &&
                MathF.Abs(Motors.Left.AngularVelocity) <= parameters.MotorSpeed * 1.02f &&
                MathF.Abs(Motors.Right.AngularVelocity) <= parameters.MotorSpeed * 1.02f,
                "The lighter chassis should stay grounded and stable under higher torque.");
        }

        Vector3 movement = _robot.GlobalPosition - _robotSpawn;
        Require(movement.Z < -0.5f && MathF.Abs(movement.X) < 0.15f,
            $"Equal commands should still drive this configuration forward. Movement={movement}.");
        GD.Print($"PASS light chassis under higher torque: traveled {-movement.Z:F2} m.");
    }

    private async Task CheckLateralTraction()
    {
        await ResetAndSettle(DriveParameters.Default with { LateralTraction = 0f });
        _robot.ApplyCentralImpulse(Vector3.Right * (_robot.Mass * 0.75f));
        await WaitForTicks(18);
        float noGripSpeed = _robot.LinearVelocity.X;

        await ResetAndSettle(DriveParameters.Default);
        _robot.ApplyCentralImpulse(Vector3.Right * (_robot.Mass * 0.75f));
        await WaitForTicks(18);
        float gripSpeed = _robot.LinearVelocity.X;
        Require(noGripSpeed > 0.25f && MathF.Abs(gripSpeed) < noGripSpeed * 0.6f,
            $"Lateral traction should resist a sideways disturbance. No grip={noGripSpeed:F2} m/s, grip={gripSpeed:F2} m/s.");
        GD.Print($"PASS lateral traction: sideways speed {noGripSpeed:F2} / {gripSpeed:F2} m/s.");
    }

    private async Task CheckBlockedDrive()
    {
        var slipSetup = DriveParameters.Default with { MotorTorque = 4f, LongitudinalTraction = 0.15f };
        await ApproachSouthWall(slipSetup);
        double initialRotation = Motors.Left.ShaftRotation;
        Vector3 initialPosition = _robot.GlobalPosition;
        await WaitForTicks(75);
        double slipRotation = Math.Abs(Motors.Left.ShaftRotation - initialRotation);
        var slipping = _arena.LeftDriveDiagnostics;
        Require(slipping.IsSlipping && !slipping.IsStalled &&
            MathF.Abs(slipping.SlipSpeed) > 0.7f && slipRotation > 3 &&
            _robot.GlobalPosition.DistanceTo(initialPosition) < 0.15f,
            $"Under reduced grip, blocked wheels should turn with very little chassis motion. Slip={slipping}, shaft rotation={slipRotation:F2} rad.");

        var stallSetup = DriveParameters.Default with { MotorTorque = 0.65f, LongitudinalTraction = 1.2f };
        await ApproachSouthWall(stallSetup);
        initialRotation = Motors.Left.ShaftRotation;
        await WaitForTicks(75);
        var stalled = _arena.LeftDriveDiagnostics;
        double stallRotation = Math.Abs(Motors.Left.ShaftRotation - initialRotation);
        Require(stalled.IsStalled && !stalled.IsSlipping &&
            stallRotation < 1 && MathF.Abs(Motors.Left.AngularVelocity) < 0.65f &&
            MathF.Abs(stalled.LoadTorque) > stallSetup.MotorTorque * 0.7f &&
            MathF.Abs(stalled.LoadTorque) < stallSetup.MotorTorque * 1.15f,
            $"With grip and low torque, a blocked wheel should stall near its torque limit. Load={stalled.LoadTorque:F2} N·m, speed={Motors.Left.AngularVelocity:F2} rad/s, shaft rotation={stallRotation:F2} rad.");
        GD.Print($"PASS wall response, traction, slip, and stall: shaft travel while blocked {slipRotation:F2} / {stallRotation:F2} rad.");
    }

    private async Task ApproachSouthWall(DriveParameters parameters)
    {
        await ResetAndSettle(parameters);
        Motors.SetMotorPowers(-1f, -1f);
        for (int tick = 0; tick < 270 && !_touchedSouthWall; tick++)
        {
            await WaitForTicks(1);
        }

        await WaitForTicks(35);
        Require(_touchedSouthWall && _robot.GlobalPosition.IsFinite() &&
            _robot.GlobalPosition.Z > 5.85f && _robot.GlobalPosition.Z < 6.35f &&
            MathF.Abs(_robot.LinearVelocity.Z) < 0.2f,
            $"The south wall should obstruct reverse travel. Contact={_touchedSouthWall}, Z={_robot.GlobalPosition.Z:F2} m, speed={_robot.LinearVelocity.Z:F2} m/s.");
    }

    private async Task CheckKeyboardControl()
    {
        var parameters = DriveParameters.Default with { MotorSpeed = 17f };
        await ResetAndSettle(parameters);
        Motors.SetMotorPowers(0.25f, -0.2f);
        SendKey(Key.Up, true);
        SendKey(Key.A, true);
        try
        {
            await WaitForTicks(4);
            Require(Motors.Left.Command == 0.25f && Motors.Right.Command == -0.2f,
                "A hardware controller should retain authority while keyboard control is disabled.");
            _arena.KeyboardControlEnabled = true;
            await WaitForTicks(4);
            Require(Motors.Right.Command > 0.7f &&
                MathF.Abs(Motors.Left.Command) < 0.15f && Motors.Right.Command > Motors.Left.Command,
                "Simultaneous forward and left input should command the right wheel faster.");
        }
        finally
        {
            SendKey(Key.Up, false);
            SendKey(Key.A, false);
        }

        SendKey(Key.R, true);
        SendKey(Key.R, false);
        await WaitForTicks(15);
        Require(MotorIsReset(Motors.Left) && MotorIsReset(Motors.Right) && _arena.Displacement < 0.03f &&
            _arena.Parameters == parameters,
            "The keyboard reset should clear hardware and chassis state while retaining active settings.");
        GD.Print("PASS keyboard selection, simultaneous drive and steering, and reset binding.");
    }

    private static bool MotorIsReset(MotorState motor)
    {
        return motor.Command == 0f && MathF.Abs(motor.AngularVelocity) < 0.05f &&
            Math.Abs(motor.ShaftRotation) < 0.02;
    }

    private async Task ResetAndSettle(DriveParameters? parameters = null)
    {
        _arena.RequestReset(parameters ?? DriveParameters.Default);
        await WaitForTicks(20);
        _touchedCrate = false;
        _touchedSouthWall = false;
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var inputEvent = new InputEventKey
        {
            Keycode = key,
            PhysicalKeycode = key,
            Pressed = pressed,
        };
        Input.ParseInputEvent(inputEvent);
        Input.FlushBufferedEvents();
    }

    private async Task WaitForTicks(int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

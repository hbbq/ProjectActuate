using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using static ProjectActuate.SensorBankChecks;
using SensorVector = System.Numerics.Vector3;

namespace ProjectActuate;

public partial class SensorSmoke : Node
{
    private const string LeftEncoder = "encoder.left";
    private const string RightEncoder = "encoder.right";
    private const string YawGyro = "gyro.yaw";
    private const string FrontRange = "distance.front";
    private const string RearRange = "distance.rear";
    private const string FrontContact = "contact.front";
    private const string RearContact = "contact.rear";

    private Arena _arena = null!;
    private RigidBody3D _robot = null!;
    private RigidBody3D _crate = null!;
    private StaticBody3D _southWall = null!;
    private Vector3 _spawn;

    private IRobotSensors Sensors => _arena.Sensors;

    public override async void _Ready()
    {
        try
        {
            SensorBankChecks.Run();
            _arena = GetNode<Arena>("Arena");
            _arena.KeyboardControlEnabled = false;
            _robot = _arena.GetNode<RigidBody3D>("Robot");
            _crate = _arena.GetNode<RigidBody3D>("Crate");
            _southWall = _arena.GetNode<StaticBody3D>("SouthWall");
            _spawn = _robot.GlobalPosition;

            Require(Sensors.AvailableSensors.Count == 7, "The arena should start with seven enabled sensors.");
            await CheckPhysicsClock();
            await CheckDistanceMounts();
            await CheckGyroscope();
            await CheckCrateContact();
            await CheckBlockedEncodersAndContacts();

            GD.Print("Sensor smoke test passed.");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PushError($"Sensor smoke test failed: {exception.Message}");
            GetTree().Quit(1);
        }
    }

    private async Task CheckPhysicsClock()
    {
        var left = Configuration<EncoderConfiguration>(LeftEncoder);
        var right = Configuration<EncoderConfiguration>(RightEncoder);
        _arena.RequestSensorConfiguration(left with { FrequencyHz = 13 });
        _arena.RequestSensorConfiguration(right with { FrequencyHz = 60 });
        await WaitForTicks(10);

        double before = Read<EncoderMeasurement>(Sensors, RightEncoder).Time;
        ulong processFramesBefore = Engine.GetProcessFrames();
        double previousLeft = Read<EncoderMeasurement>(Sensors, LeftEncoder).Time;
        int leftUpdates = 0;
        for (int tick = 0; tick < 120; tick++)
        {
            await WaitForTicks(1);
            double time = Read<EncoderMeasurement>(Sensors, LeftEncoder).Time;
            if (time > previousLeft)
            {
                leftUpdates++;
                previousLeft = time;
            }
        }

        double elapsed = Read<EncoderMeasurement>(Sensors, RightEncoder).Time - before;
        Require(Near(elapsed, 2) && leftUpdates == 26,
            $"120 physics ticks should advance two seconds and deliver 26 samples at 13 Hz. Elapsed={elapsed:F4}, samples={leftUpdates}.");
        ulong processFrames = Engine.GetProcessFrames() - processFramesBefore;
        GD.Print($"PASS sensor clock: {elapsed:F3} s and {leftUpdates} samples over 120 physics ticks and {processFrames} process frames.");

        _arena.RequestSensorConfiguration(left);
        _arena.RequestSensorConfiguration(right);
        await WaitForTicks(4);
    }

    private async Task CheckDistanceMounts()
    {
        await ResetAndSettle();
        double frontDistance = Distance(FrontRange);
        double rearDistance = Distance(RearRange);
        Require(Near(frontDistance, 2.89, 0.06) && Near(rearDistance, 2.16, 0.06),
            $"The spawn rays should see the crate and south wall at the known distances. Front={frontDistance:F2}, rear={rearDistance:F2} m.");

        _robot.GlobalBasis = new Basis(Vector3.Up, Mathf.Pi);
        _robot.Sleeping = false;
        await WaitForTicks(16);
        Require(Near(Distance(FrontRange), rearDistance, 0.05) &&
            Near(Distance(RearRange), frontDistance, 0.05),
            "Rotating the chassis by half a turn should transform both ray origins and directions.");

        var initial = Configuration<DistanceConfiguration>(FrontRange);
        await ResetAndSettle();
        _arena.RequestSensorConfiguration(initial with { Position = new SensorVector(0, 0.12f, 0.95f) });
        await WaitForTicks(10);
        double throughChassis = Distance(FrontRange);
        Require(Near(throughChassis, 4.48, 0.06),
            $"A ray cast from outside and through the chassis should ignore its own collider. Distance={throughChassis:F2} m.");

        _arena.RequestSensorConfiguration(initial with { Range = 1 });
        await WaitForTicks(10);
        var noReturn = Read<DistanceMeasurement>(Sensors, FrontRange);
        Require(noReturn.Status == SensorStatus.NoReturn && noReturn.Distance is null &&
            _crate.GlobalPosition.Z < _robot.GlobalPosition.Z - 1f,
            "The developer can see a crate that the short-range robot sensor cannot observe.");

        _arena.RequestSensorConfiguration(initial);
        await WaitForTicks(5);
        GD.Print($"PASS mounted distance rays and self-exclusion: crate {frontDistance:F2} m, wall {rearDistance:F2} m, through-chassis {throughChassis:F2} m.");
    }

    private async Task CheckGyroscope()
    {
        var initial = Configuration<GyroscopeConfiguration>(YawGyro);
        _arena.RequestSensorConfiguration(initial with { FrequencyHz = 60 });
        await ResetAndSettle();
        _arena.Motors.SetMotorPowers(-0.65f, 0.65f);
        await WaitForTicks(32);
        var free = Read<GyroscopeMeasurement>(Sensors, YawGyro);
        Require(free.Status == SensorStatus.Valid && free.AngularVelocity > 0.7 &&
            Near(free.AngularVelocity, _robot.AngularVelocity.Y, 0.45),
            $"The gyro should track actual yaw during a spin. Sample={free.AngularVelocity:F2} rad/s.");

        await ResetAndSettle();
        // Two static rails closely bracket the collision box and physically resist yaw.
        var leftStop = AddYawStop(-0.64f);
        var rightStop = AddYawStop(0.64f);
        await WaitForTicks(12);
        _arena.Motors.SetMotorPowers(-0.65f, 0.65f);
        await WaitForTicks(82);
        var obstructed = Read<GyroscopeMeasurement>(Sensors, YawGyro);
        Require(_arena.Motors.Left.Command < -0.5f && _arena.Motors.Right.Command > 0.5f &&
            obstructed.Status == SensorStatus.Valid && Math.Abs(obstructed.AngularVelocity) < 0.35 &&
            Near(obstructed.AngularVelocity, _robot.AngularVelocity.Y, 0.35),
            $"The same command should produce low gyro yaw when rails obstruct rotation. Sample={obstructed.AngularVelocity:F2} rad/s.");
        leftStop.QueueFree();
        rightStop.QueueFree();

        _arena.RequestSensorConfiguration(initial);
        await ResetAndSettle();
        GD.Print($"PASS gyroscope during free and obstructed rotation: {free.AngularVelocity:F2} / {obstructed.AngularVelocity:F2} rad/s.");
    }

    private StaticBody3D AddYawStop(float offset)
    {
        var stop = new StaticBody3D
        {
            Position = _spawn + new Vector3(offset, 0f, 0f),
        };
        stop.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(0.12f, 0.65f, 2f) } });
        _arena.AddChild(stop);
        return stop;
    }

    private async Task CheckCrateContact()
    {
        var initial = Configuration<ContactConfiguration>(FrontContact);
        _arena.RequestSensorConfiguration(initial with { FrequencyHz = 60 });
        await ResetAndSettle();
        Require(!Read<ContactMeasurement>(Sensors, FrontContact).Pressed &&
            !Read<ContactMeasurement>(Sensors, RearContact).Pressed,
            "Neither contact should report the supporting floor while the chassis is idle.");

        _arena.Motors.SetMotorPowers(1f, 1f);
        bool frontPressed = false;
        for (int tick = 0; tick < 180 && !frontPressed; tick++)
        {
            await WaitForTicks(1);
            frontPressed = Read<ContactMeasurement>(Sensors, FrontContact).Pressed &&
                _robot.GetCollidingBodies().Contains(_crate);
        }

        Require(frontPressed && !Read<ContactMeasurement>(Sensors, RearContact).Pressed,
            "Crate contact should press the front footprint and leave the rear footprint clear.");
        _arena.RequestSensorConfiguration(initial);
        GD.Print("PASS front contact while pushing the crate.");
    }

    private async Task CheckBlockedEncodersAndContacts()
    {
        var slip = DriveParameters.Default with { MotorTorque = 4f, LongitudinalTraction = 0.15f };
        await DriveIntoSouthWall(slip);
        Require(Read<ContactMeasurement>(Sensors, RearContact).Pressed &&
            !Read<ContactMeasurement>(Sensors, FrontContact).Pressed,
            "South wall contact on reverse should press the rear footprint only.");

        var rear = Configuration<ContactConfiguration>(RearContact);
        var front = Configuration<ContactConfiguration>(FrontContact);
        _arena.RequestSensorConfiguration(rear with { Enabled = false });
        _arena.RequestSensorConfiguration(front with { Position = rear.Position });
        await WaitForTicks(12);
        Require(Sensors.ReadLatest(RearContact) is null &&
            Sensors.AvailableSensors.All(sensor => sensor.Id != RearContact) &&
            _robot.GetCollidingBodies().Contains(_southWall) &&
            Read<ContactMeasurement>(Sensors, FrontContact).Pressed,
            "A disabled rear contact should be hidden from the robot. A second contact at that mount should detect the known wall.");
        _arena.RequestSensorConfiguration(rear);
        _arena.RequestSensorConfiguration(front);
        await WaitForTicks(8);

        long slipStart = Read<EncoderMeasurement>(Sensors, LeftEncoder).Ticks;
        Vector3 blockedPosition = _robot.GlobalPosition;
        await WaitForTicks(72);
        long slipTicks = Read<EncoderMeasurement>(Sensors, LeftEncoder).Ticks - slipStart;
        Require(slipTicks < -650 && _arena.LeftDriveDiagnostics.IsSlipping &&
            _robot.GlobalPosition.DistanceTo(blockedPosition) < 0.1f,
            $"Blocked slipping should accumulate signed encoder ticks without appreciable chassis travel. Delta={slipTicks} ticks.");

        var stall = DriveParameters.Default with { MotorTorque = 0.65f, LongitudinalTraction = 1.2f };
        await DriveIntoSouthWall(stall);
        long stallStart = Read<EncoderMeasurement>(Sensors, LeftEncoder).Ticks;
        await WaitForTicks(72);
        long stallTicks = Read<EncoderMeasurement>(Sensors, LeftEncoder).Ticks - stallStart;
        Require(Math.Abs(stallTicks) < Math.Abs(slipTicks) / 8 && _arena.LeftDriveDiagnostics.IsStalled &&
            Read<ContactMeasurement>(Sensors, RearContact).Pressed,
            $"Under stall, an obstructed chassis should show much less encoder progress. Delta={stallTicks} ticks.");

        _arena.RequestSensorConfiguration(rear with { FrequencyHz = 12 });
        await WaitForTicks(7);
        await ResetAndSettle();
        var left = Read<EncoderMeasurement>(Sensors, LeftEncoder);
        var right = Read<EncoderMeasurement>(Sensors, RightEncoder);
        var rearAfterReset = Read<ContactMeasurement>(Sensors, RearContact);
        Require(left.Status == SensorStatus.Valid && left.Time < 0.4 && left.Ticks == 0 &&
            left.DeltaTicks == 0 && right.Ticks == 0 && !rearAfterReset.Pressed &&
            Configuration<ContactConfiguration>(RearContact).FrequencyHz == 12,
            "Reset should clear shaft and contact sample history and preserve the edited configuration.");

        GD.Print($"PASS rear contact, mounting edits, availability, and sensor reset. Blocked reverse encoder delta: slip {slipTicks}, stall {stallTicks} ticks.");
    }

    private async Task DriveIntoSouthWall(DriveParameters parameters)
    {
        await ResetAndSettle(parameters);
        _arena.Motors.SetMotorPowers(-1f, -1f);
        for (int tick = 0; tick < 270 && !_robot.GetCollidingBodies().Contains(_southWall); tick++)
        {
            await WaitForTicks(1);
        }

        await WaitForTicks(45);
        Require(_robot.GetCollidingBodies().Contains(_southWall) && Math.Abs(_robot.LinearVelocity.Z) < 0.2,
            "The chassis should be stationary against the south wall.");
    }

    private T Configuration<T>(string id) where T : SensorConfiguration =>
        (T)_arena.SensorConfigurations.Single(configuration => configuration.Id == id);

    private double Distance(string id)
    {
        var sample = Read<DistanceMeasurement>(Sensors, id);
        return sample.Status == SensorStatus.Valid && sample.Distance is { } distance
            ? distance
            : throw new InvalidOperationException($"Expected a valid distance from {id}. Received {sample.Status}.");
    }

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
}


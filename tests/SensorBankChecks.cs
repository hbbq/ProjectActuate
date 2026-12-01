using System;
using System.Linq;
using Vector3 = System.Numerics.Vector3;

namespace ProjectActuate;

internal static class SensorBankChecks
{
    internal static void Run()
    {
        CheckEncoderInstancesAndCadence();
        CheckGyroscopeAndDistanceResolution();
        CheckAvailabilityAndReset();
    }

    private static void CheckEncoderInstancesAndCadence()
    {
        const double tickAngle = Math.Tau / 8;
        const double step = 1.0 / 60;
        double leftShaft = 1.25 * tickAngle;
        double rightShaft = -3.4 * tickAngle;
        var left = new EncoderConfiguration("encoder.left", true, 10, 8);
        var right = new EncoderConfiguration("encoder.right", true, 60, 8);
        int leftSamples = 0;
        var bank = new SensorBank([left, right], id =>
        {
            if (id == right.Id)
            {
                return rightShaft;
            }

            leftSamples++;
            return leftShaft;
        }, () => 0, _ => null, _ => false);

        bank.Advance(0);
        var pending = Read<EncoderMeasurement>(bank, left.Id);
        Require(pending.Status == SensorStatus.Pending && pending.Time == 0 && leftSamples == 0,
            "No sample should be taken while simulation time is stationary.");

        bank.Advance(step);
        var leftFirst = Read<EncoderMeasurement>(bank, left.Id);
        var rightFirst = Read<EncoderMeasurement>(bank, right.Id);
        Require(leftFirst.Status == SensorStatus.Valid && leftFirst.Ticks == 1 &&
            leftFirst.DeltaTicks == 0 && leftFirst.AngularVelocity is null &&
            rightFirst.Ticks == -3 && Near(leftFirst.Time, step) && Near(rightFirst.Time, step),
            "First signed encoder samples should truncate toward zero and prime independent histories.");

        leftShaft = -1.6 * tickAngle;
        rightShaft = 2.2 * tickAngle;
        for (int tick = 0; tick < 5; tick++)
        {
            bank.Advance(step);
        }

        var rightUpdated = Read<EncoderMeasurement>(bank, right.Id);
        Require(Read<EncoderMeasurement>(bank, left.Id) == leftFirst &&
            rightUpdated.Ticks == 2 && Near(rightUpdated.Time, 6 * step),
            "A slower sensor should retain its last value while a faster sensor updates.");
        bank.Advance(step);
        var leftUpdate = Read<EncoderMeasurement>(bank, left.Id);
        Require(leftUpdate.Ticks == -1 && leftUpdate.DeltaTicks == -2 &&
            leftUpdate.AngularVelocity is { } velocity && Near(velocity, -2 * tickAngle / (6 * step)) &&
            Near(leftUpdate.Time, 7 * step),
            "A signed encoder update should derive its rate from quantized ticks and elapsed simulation time.");

        var rightBeforeEdit = Read<EncoderMeasurement>(bank, right.Id);
        bank.Configure(left with { TicksPerRevolution = 16 });
        Require(Read<EncoderMeasurement>(bank, left.Id).Status == SensorStatus.Pending &&
            Read<EncoderMeasurement>(bank, right.Id) == rightBeforeEdit,
            "Reconfiguring one sensor should leave the other sensor's sample and schedule intact.");
        bank.Advance(step);
        var leftAfterEdit = Read<EncoderMeasurement>(bank, left.Id);
        Require(leftAfterEdit.Ticks == -3 && leftAfterEdit.DeltaTicks == 0 &&
            leftAfterEdit.AngularVelocity is null && Near(leftAfterEdit.Time, 8 * step),
            "A new encoder resolution should apply without inheriting the old delta history.");
        int beforeGap = leftSamples;
        bank.Advance(0.52);
        Require(leftSamples == beforeGap + 1 &&
            Near(Read<EncoderMeasurement>(bank, left.Id).Time, 8 * step + 0.52),
            "A large simulation step should sample once at its actual time and skip missed periods.");
        Godot.GD.Print("PASS independent encoder instances, simulation cadence, and signed quantization.");
    }

    private static void CheckGyroscopeAndDistanceResolution()
    {
        double yaw = -0.625;
        double? distance = 1.26;
        var gyro = new GyroscopeConfiguration("gyro.yaw", true, 30, 0.25, 2);
        var front = new DistanceConfiguration("distance.front", true, 30, Vector3.Zero, -Vector3.UnitZ, 2, 0.1);
        var bank = new SensorBank([gyro, front], _ => 0, () => yaw, _ => distance, _ => false);
        bank.Advance(1.0 / 60);
        var measuredYaw = Read<GyroscopeMeasurement>(bank, gyro.Id);
        var measuredDistance = Read<DistanceMeasurement>(bank, front.Id);
        Require(measuredYaw.Status == SensorStatus.Valid && Near(measuredYaw.AngularVelocity, -0.75) &&
            measuredDistance.Status == SensorStatus.Valid && measuredDistance.Distance is { } sampled &&
            Near(sampled, 1.3),
            "Gyro and distance samples should quantize their injected source values.");

        yaw = 2.4;
        distance = 2.05;
        bank.Advance(1.0 / 30);
        measuredYaw = Read<GyroscopeMeasurement>(bank, gyro.Id);
        measuredDistance = Read<DistanceMeasurement>(bank, front.Id);
        Require(measuredYaw.Status == SensorStatus.Saturated && Near(measuredYaw.AngularVelocity, 2) &&
            measuredDistance.Status == SensorStatus.NoReturn && measuredDistance.Distance is null,
            "An over-range gyro should saturate and an over-range ray should return no numeric distance.");

        distance = null;
        bank.Advance(1.0 / 30);
        measuredDistance = Read<DistanceMeasurement>(bank, front.Id);
        Require(measuredDistance.Status == SensorStatus.NoReturn && measuredDistance.Distance is null,
            "An absent distance echo should return NoReturn with no numeric distance.");
        Godot.GD.Print("PASS gyro quantization and saturation, distance quantization and no-return.");
    }

    private static void CheckAvailabilityAndReset()
    {
        var front = new ContactConfiguration("contact.front", true, 30, -Vector3.UnitZ, 0.75);
        var rear = new ContactConfiguration("contact.rear", false, 30, Vector3.UnitZ, 0.75);
        var bank = new SensorBank([front, rear], _ => 0, () => 0, _ => null, contact => contact.Position.Z < 0);
        IRobotSensors robot = bank;
        Require(robot.AvailableSensors.Select(sensor => sensor.Id).SequenceEqual([front.Id]) &&
            robot.ReadLatest(rear.Id) is null && robot.ReadLatest("uninstalled") is null,
            "The robot-facing interface should expose only installed, enabled sensors.");

        bank.Advance(1.0 / 60);
        Require(Read<ContactMeasurement>(robot, front.Id).Pressed,
            "Contact sampling should read the corresponding mount.");
        bank.Configure(rear with { Enabled = true });
        Require(Read<ContactMeasurement>(robot, rear.Id).Status == SensorStatus.Pending &&
            robot.AvailableSensors.Count == 2,
            "Re-enabled sensors should appear with a pending sample.");
        bank.Advance(1.0 / 60);
        Require(!Read<ContactMeasurement>(robot, rear.Id).Pressed &&
            Read<ContactMeasurement>(robot, front.Id).Pressed,
            "Front and rear contacts should retain independent values.");

        bank.Configure(front with { Enabled = false });
        bank.Reset();
        var pending = Read<ContactMeasurement>(robot, rear.Id);
        Require(robot.ReadLatest(front.Id) is null && robot.AvailableSensors.Count == 1 &&
            pending.Status == SensorStatus.Pending && pending.Time == 0 &&
            bank.Configurations.Count == 2,
            "Reset should clear measurement history and preserve installed sensor configuration.");
        bank.Advance(1.0 / 60);
        Require(Near(Read<ContactMeasurement>(robot, rear.Id).Time, 1.0 / 60),
            "The sensor clock should restart from simulation time zero on reset.");
        Godot.GD.Print("PASS enabled and disabled sensors, independent contact readings, and reset history.");
    }

    internal static T Read<T>(IRobotSensors sensors, string id) where T : SensorMeasurement
    {
        if (sensors.ReadLatest(id) is T sample)
        {
            return sample;
        }

        throw new InvalidOperationException($"Expected {typeof(T).Name} for {id}.");
    }

    internal static bool Near(double actual, double expected, double tolerance = 0.00001) =>
        Math.Abs(actual - expected) <= tolerance;

    internal static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}


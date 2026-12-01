using System;
using System.Linq;

namespace ProjectActuate;

/// <summary>Runs one operation against drive commands, sensor readings and caller-supplied simulation time.</summary>
public sealed class MotionRunner(
    IDriveCommands commands, IRobotSensors sensors,
    Func<MotionDriveProfile> profile, Func<string, FirmwareSensorInfo?> sensorInfo)
{
    private const double TimeTolerance = 1e-9;
    private const double MinimumSampleLifetime = 0.15;
    private const double EncoderProgressSpeedPerPower = 0.12;
    private const double GyroProgressSpeed = 0.025;
    private const double GyroSlowdownAngle = 0.6;
    private const double GyroMinimumPowerFraction = 0.25;

    private MotionRequest? _request;
    private MotionDriveProfile _startingProfile;
    private FirmwareSensorInfo[] _bindings = [];
    private double[] _lastSampleTimes = [];
    private double _startedAt;
    private double _now;
    private double _progressCheckedAt;
    private double _progressAtLastCheck;
    private (long Left, long Right)? _encoderOrigin;
    private GyroscopeMeasurement? _priorGyro;
    private bool _drivePrimed;

    public MotionResult Result { get; private set; } = IdleResult();
    public bool IsActive => _request is not null;

    public MotionAvailability GetAvailability(MotionKind kind, string? sensorId = null) =>
        Resolve(kind, sensorId, profile(), out _);

    public bool TryStart(MotionRequest request, double now, out string rejection)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!double.IsFinite(now) || now < 0)
        {
            rejection = "Simulation time must be finite and nonnegative.";
            return false;
        }

        if (request.Kind == MotionKind.Stop)
        {
            Stop();
            rejection = "";
            return true;
        }

        if (IsActive)
        {
            rejection = "An operation already owns the drive.";
            return false;
        }

        if (!Enum.IsDefined(request.Kind))
        {
            rejection = "Unknown motion operation.";
            return false;
        }

        rejection = ValidateArguments(request);
        if (rejection.Length != 0)
        {
            return false;
        }

        MotionDriveProfile driveProfile = profile();
        MotionAvailability availability = Resolve(request.Kind, request.SensorId, driveProfile, out var bindings);
        if (!availability.Available)
        {
            rejection = availability.Reason;
            return false;
        }

        _request = request;
        _startingProfile = driveProfile;
        _bindings = bindings;
        _lastSampleTimes = new double[bindings.Length];
        Array.Fill(_lastSampleTimes, double.NegativeInfinity);
        _startedAt = _now = _progressCheckedAt = now;
        _progressAtLastCheck = 0;
        _encoderOrigin = null;
        _priorGyro = null;
        _drivePrimed = false;
        Result = new(request.Kind, MotionStatus.Running, 0,
            HasMeasuredProgress(request.Kind) || IsTimed(request.Kind) ? 0 : null, null, "Running.");
        Update(now);
        return true;
    }

    public void Update(double now)
    {
        if (_request is not { } request)
        {
            return;
        }

        if (!double.IsFinite(now) || now < _now)
        {
            Finish(MotionStatus.Failed, "Simulation time moved backwards or became invalid.");
            return;
        }

        _now = now;
        Result = Result with { Elapsed = now - _startedAt, Reason = "Running." };
        MotionDriveProfile driveProfile = profile();
        string? reason = MissingDriveCapability(request.Kind, driveProfile);
        if (reason is not null)
        {
            Finish(MotionStatus.Failed, reason);
            return;
        }

        if (IsTimed(request.Kind))
        {
            UpdateTimed(request);
            return;
        }

        if (Result.Elapsed + TimeTolerance >= request.Timeout)
        {
            Finish(MotionStatus.TimedOut, "Operation reached its simulation-time deadline.");
            return;
        }

        switch (request.Kind)
        {
            case MotionKind.DriveDistance:
                if (driveProfile.WheelDiameter != _startingProfile.WheelDiameter ||
                    driveProfile.MotorTurnsPerWheelTurn != _startingProfile.MotorTurnsPerWheelTurn ||
                    driveProfile.LeftEncoderId != _startingProfile.LeftEncoderId ||
                    driveProfile.RightEncoderId != _startingProfile.RightEncoderId)
                {
                    Finish(MotionStatus.Failed, "Drive geometry or encoder binding changed during the operation.");
                    return;
                }
                UpdateDriveDistance(request);
                break;
            case MotionKind.TurnAngle:
                UpdateTurnAngle(request);
                break;
            case MotionKind.DriveUntilDistance:
            case MotionKind.DriveUntilContact:
                UpdateDriveUntil(request);
                break;
        }
    }

    public void Cancel(string reason)
    {
        if (IsActive)
        {
            Finish(MotionStatus.Cancelled, reason);
        }
    }

    public void Stop()
    {
        if (IsActive)
        {
            Finish(MotionStatus.Cancelled, "Stop requested. Zero motor power issued.");
            return;
        }

        WriteDrive(0, 0);
        Result = new(MotionKind.Stop, MotionStatus.Completed, 0, 1, null, "Zero motor power issued.");
    }

    public void Reset()
    {
        _request = null;
        WriteDrive(0, 0);
        Result = IdleResult();
    }

    private void UpdateTimed(MotionRequest request)
    {
        if (Result.Elapsed + TimeTolerance >= request.Target)
        {
            Finish(MotionStatus.Completed, "Requested duration elapsed.");
            return;
        }

        Result = Result with { Progress = Fraction(Result.Elapsed, request.Target) };
        switch (request.Kind)
        {
            case MotionKind.DriveFor:
                WriteDrive(request.Power, request.Power);
                break;
            case MotionKind.TurnFor:
                WriteDrive(-request.Power, request.Power);
                break;
            case MotionKind.Wait:
                WriteDrive(0, 0);
                break;
        }
    }

    private void UpdateDriveDistance(MotionRequest request)
    {
        var left = ReadSensor<EncoderMeasurement>(0);
        var right = IsActive ? ReadSensor<EncoderMeasurement>(1) : null;
        if (left is null || right is null)
        {
            return;
        }

        if (_encoderOrigin is null)
        {
            _encoderOrigin = (left.Ticks, right.Ticks);
            _progressCheckedAt = _now;
            _drivePrimed = true;
        }

        var origin = _encoderOrigin.Value;
        double leftTurns = (double)((Int128)left.Ticks - origin.Left) / _bindings[0].TicksPerRevolution;
        double rightTurns = (double)((Int128)right.Ticks - origin.Right) / _bindings[1].TicksPerRevolution;
        double metresPerTurn = MetresPerMotorTurn(_startingProfile);
        double estimate = (leftTurns * 0.5 + rightTurns * 0.5) * metresPerTurn;
        if (UpdateMeasuredProgress(request, estimate, Math.Min(left.Time, right.Time),
            EncoderProgressSpeedPerPower * request.Power))
        {
            double power = Math.CopySign(request.Power, request.Target);
            WriteDrive(power, power);
        }
    }

    private void UpdateTurnAngle(MotionRequest request)
    {
        var reading = ReadSensor<GyroscopeMeasurement>(0);
        if (reading is null)
        {
            return;
        }

        if (!double.IsFinite(reading.AngularVelocity))
        {
            Finish(MotionStatus.Failed, $"Sensor {_bindings[0].Id} returned an invalid angular rate.");
            return;
        }

        double angle = Result.Estimate ?? 0;
        if (_priorGyro is { } previous && reading.Time > previous.Time)
        {
            double interval = reading.Time - previous.Time;
            if (interval > SampleLifetime(_bindings[0]) + TimeTolerance)
            {
                Finish(MotionStatus.Failed, $"Sensor {_bindings[0].Id} missed too much of the turn.");
                return;
            }

            // Integrate only the part of the first observed interval after the start.
            double from = Math.Max(previous.Time, _startedAt);
            if (reading.Time > from)
            {
                double position = (from - previous.Time) / interval;
                double fromRate = (1 - position) * previous.AngularVelocity + position * reading.AngularVelocity;
                angle += (fromRate * 0.5 + reading.AngularVelocity * 0.5) * (reading.Time - from);
            }
        }

        if (!_drivePrimed)
        {
            _progressCheckedAt = _now;
            _drivePrimed = true;
        }
        if (_priorGyro is null || reading.Time > _priorGyro.Time)
        {
            _priorGyro = reading;
        }

        if (UpdateMeasuredProgress(request, angle, reading.Time, GyroProgressSpeed))
        {
            double remaining = Math.Abs(request.Target) - angle * Math.Sign(request.Target);
            double fraction = Math.Clamp(remaining / GyroSlowdownAngle, GyroMinimumPowerFraction, 1);
            double power = Math.CopySign(request.Power * fraction, request.Target);
            WriteDrive(-power, power);
        }
    }

    private void UpdateDriveUntil(MotionRequest request)
    {
        bool triggerReached;
        if (request.Kind == MotionKind.DriveUntilDistance)
        {
            DistanceMeasurement? reading = ReadSensor<DistanceMeasurement>(0, allowsNoReturn: true);
            if (reading is null)
            {
                return;
            }

            if (reading.Status == SensorStatus.Valid)
            {
                if (reading.Distance is not { } distance || !double.IsFinite(distance) || distance < 0)
                {
                    Finish(MotionStatus.Failed, $"Sensor {_bindings[0].Id} returned an invalid distance.");
                    return;
                }
                Result = Result with { Estimate = distance };
                triggerReached = distance <= request.Target;
            }
            else if (reading.Distance is null)
            {
                Result = Result with { Estimate = null };
                triggerReached = false;
            }
            else
            {
                Finish(MotionStatus.Failed, $"Sensor {_bindings[0].Id} returned an inconsistent distance.");
                return;
            }
        }
        else
        {
            ContactMeasurement? reading = ReadSensor<ContactMeasurement>(0);
            if (reading is null)
            {
                return;
            }
            triggerReached = reading.Pressed;
        }

        if (triggerReached)
        {
            Finish(MotionStatus.Completed, request.Kind == MotionKind.DriveUntilDistance
                ? "Distance sensor reached the requested threshold." : "Contact sensor was pressed.");
            return;
        }

        _drivePrimed = true;
        WriteDrive(request.Power, request.Power);
    }

    private bool UpdateMeasuredProgress(MotionRequest request, double estimate, double sampleAt, double minimumSpeed)
    {
        if (!double.IsFinite(estimate))
        {
            Finish(MotionStatus.Failed, "Motion estimate became invalid.");
            return false;
        }

        double signedProgress = estimate * Math.Sign(request.Target);
        Result = Result with { Estimate = estimate, Progress = Fraction(signedProgress, Math.Abs(request.Target)) };
        if (signedProgress >= Math.Abs(request.Target))
        {
            Finish(MotionStatus.Completed, "Sensor estimate reached the requested target.");
            return false;
        }

        double interval = sampleAt - _progressCheckedAt;
        if (interval + TimeTolerance >= request.NoProgressTimeout)
        {
            if (signedProgress - _progressAtLastCheck + TimeTolerance < minimumSpeed * interval)
            {
                Finish(MotionStatus.Blocked, "Sensor progress toward the target was too slow.");
                return false;
            }

            _progressCheckedAt = sampleAt;
            _progressAtLastCheck = signedProgress;
        }

        return true;
    }

    private T? ReadSensor<T>(int index, bool allowsNoReturn = false) where T : SensorMeasurement
    {
        FirmwareSensorInfo bound = _bindings[index];
        if (FindSensor(bound.Id, bound.Kind) != bound)
        {
            Finish(MotionStatus.Failed, $"Sensor {bound.Id} was disabled, removed or reconfigured.");
            return null;
        }

        if (sensors.ReadLatest(bound.Id) is not T reading)
        {
            Finish(MotionStatus.Failed, $"Sensor {bound.Id} returned an unavailable or incompatible reading.");
            return null;
        }

        double lifetime = SampleLifetime(bound);
        if (reading.Status == SensorStatus.Pending)
        {
            if (_drivePrimed || Result.Elapsed + TimeTolerance >= lifetime)
            {
                Finish(MotionStatus.Failed, $"Sensor {bound.Id} has no current sample.");
            }
            else
            {
                WriteDrive(0, 0);
                Result = Result with { Reason = $"Waiting for sensor {bound.Id}." };
            }

            return null;
        }

        if (!double.IsFinite(reading.Time) || reading.Time < 0 || reading.Time > _now + TimeTolerance ||
            _now - reading.Time > lifetime + TimeTolerance || reading.Time < _lastSampleTimes[index])
        {
            Finish(MotionStatus.Failed, $"Sensor {bound.Id} returned a stale or invalid timestamp.");
            return null;
        }

        if (reading.Status != SensorStatus.Valid &&
            !(allowsNoReturn && reading.Status == SensorStatus.NoReturn))
        {
            Finish(MotionStatus.Failed, $"Sensor {bound.Id} reported {reading.Status}.");
            return null;
        }

        _lastSampleTimes[index] = reading.Time;
        return reading;
    }

    private MotionAvailability Resolve(
        MotionKind kind, string? sensorId, MotionDriveProfile drive, out FirmwareSensorInfo[] bindings)
    {
        bindings = [];
        string? reason = MissingDriveCapability(kind, drive);
        if (reason is not null)
        {
            return new(false, reason);
        }

        switch (kind)
        {
            case MotionKind.DriveDistance:
                double metresPerTurn = MetresPerMotorTurn(drive);
                if (!IsPositiveFinite(drive.WheelDiameter) || !IsPositiveFinite(drive.MotorTurnsPerWheelTurn) ||
                    !IsPositiveFinite(metresPerTurn))
                {
                    return new(false, "DriveDistance requires a known wheel diameter and transmission ratio.");
                }
                if (FindSensor(drive.LeftEncoderId, SensorKind.Encoder) is not { } left ||
                    FindSensor(drive.RightEncoderId, SensorKind.Encoder) is not { } right || left.Id == right.Id)
                {
                    return new(false, "DriveDistance requires distinct enabled left and right shaft encoders with known resolution.");
                }
                bindings = [left, right];
                return new(true, $"Uses encoders {left.Id} and {right.Id}.");

            case MotionKind.TurnAngle:
                if (FindSensor(sensorId ?? drive.GyroId, SensorKind.Gyroscope) is not { } gyro)
                {
                    return new(false, "TurnAngle requires an enabled yaw gyroscope.");
                }
                bindings = [gyro];
                return new(true, $"Uses yaw gyroscope {gyro.Id}.");

            case MotionKind.DriveUntilDistance:
            case MotionKind.DriveUntilContact:
                SensorKind required = kind == MotionKind.DriveUntilDistance ? SensorKind.Distance : SensorKind.Contact;
                if (FindSensor(sensorId, required) is not { } sensor)
                {
                    return new(false, $"Select an enabled {required.ToString().ToLowerInvariant()} sensor.");
                }
                bindings = [sensor];
                return new(true, $"Uses sensor {sensor.Id}.");

            case MotionKind.DriveFor:
            case MotionKind.TurnFor:
                return new(true, "Uses the drive and simulation time.");
            case MotionKind.Wait:
            case MotionKind.Stop:
                return new(true, "Requires no sensors.");
            default:
                return new(false, "Unknown motion operation.");
        }
    }

    private FirmwareSensorInfo? FindSensor(string? id, SensorKind kind)
    {
        if (string.IsNullOrWhiteSpace(id) || sensorInfo(id) is not { } info ||
            info.Id != id || info.Kind != kind || !IsPositiveFinite(info.FrequencyHz) ||
            !double.IsFinite(3 / info.FrequencyHz) || kind == SensorKind.Encoder && info.TicksPerRevolution <= 0 ||
            !sensors.AvailableSensors.Any(sensor => sensor.Id == id && sensor.Kind == kind))
        {
            return null;
        }

        return info;
    }

    internal static string ValidateArguments(MotionRequest request)
    {
        if (IsTimed(request.Kind) && !IsPositiveFinite(request.Target))
        {
            return "Duration must be a positive finite number of seconds.";
        }

        if (HasMeasuredProgress(request.Kind) && (!double.IsFinite(request.Target) || request.Target == 0))
        {
            return "The signed motion target must be finite and nonzero.";
        }

        if (request.Kind == MotionKind.DriveUntilDistance && (!double.IsFinite(request.Target) || request.Target < 0))
        {
            return "The distance threshold must be a finite nonnegative number of metres.";
        }

        if (request.Kind != MotionKind.Wait &&
            (!double.IsFinite(request.Power) || (float)request.Power == 0 || Math.Abs(request.Power) > 1 ||
            HasMeasuredProgress(request.Kind) && request.Power < 0))
        {
            return HasMeasuredProgress(request.Kind)
                ? "Power must be a positive magnitude up to 1."
                : "Signed power must be nonzero and between -1 and 1.";
        }

        if (!IsTimed(request.Kind) && !IsPositiveFinite(request.Timeout))
        {
            return "Timeout must be a positive finite number of seconds.";
        }

        if (HasMeasuredProgress(request.Kind) && !IsPositiveFinite(request.NoProgressTimeout))
        {
            return "The no-progress window must be a positive finite number of seconds.";
        }

        return "";
    }

    private static string? MissingDriveCapability(MotionKind kind, MotionDriveProfile drive) => kind switch
    {
        MotionKind.DriveFor or MotionKind.DriveDistance or MotionKind.DriveUntilDistance or MotionKind.DriveUntilContact
            when !drive.CanDrive => "This robot does not support forward and reverse drive commands.",
        MotionKind.TurnFor or MotionKind.TurnAngle
            when !drive.CanTurn => "This robot does not support differential turn commands.",
        _ => null,
    };

    private static bool IsTimed(MotionKind kind) => kind is MotionKind.DriveFor or MotionKind.TurnFor or MotionKind.Wait;
    private static bool HasMeasuredProgress(MotionKind kind) => kind is MotionKind.DriveDistance or MotionKind.TurnAngle;
    private static bool IsPositiveFinite(double value) => value > 0 && double.IsFinite(value);
    private static double MetresPerMotorTurn(MotionDriveProfile drive) =>
        Math.PI * drive.WheelDiameter / drive.MotorTurnsPerWheelTurn;
    private static double SampleLifetime(FirmwareSensorInfo sensor) =>
        Math.Max(MinimumSampleLifetime, 3 / sensor.FrequencyHz);
    private static double Fraction(double value, double maximum) => Math.Clamp(value / maximum, 0, 1);
    private static MotionResult IdleResult() => new(null, MotionStatus.Idle, 0, null, null, "Ready.");

    private void WriteDrive(double left, double right) => commands.SetMotorPowers((float)left, (float)right);

    private void Finish(MotionStatus status, string reason)
    {
        WriteDrive(0, 0);
        _request = null;
        Result = Result with
        {
            Status = status,
            Progress = status == MotionStatus.Completed ? 1 : Result.Progress,
            Reason = reason,
        };
    }
}

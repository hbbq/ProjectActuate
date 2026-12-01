using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace ProjectActuate;

/// <summary>Samples individual sensors against a shared simulation clock.</summary>
internal sealed class SensorBank : IRobotSensors
{
    private readonly Dictionary<string, SampledSensor> _sensors = new(StringComparer.Ordinal);
    private readonly Func<string, double> _shaftRotation;
    private readonly Func<double> _yawRate;
    private readonly Func<DistanceConfiguration, double?> _distance;
    private readonly Func<ContactConfiguration, bool> _contact;
    private double _time;
    private double _timeCorrection;

    internal SensorBank(
        IEnumerable<SensorConfiguration> configurations,
        Func<string, double> shaftRotation,
        Func<double> yawRate,
        Func<DistanceConfiguration, double?> distance,
        Func<ContactConfiguration, bool> contact)
    {
        ArgumentNullException.ThrowIfNull(configurations);
        _shaftRotation = shaftRotation ?? throw new ArgumentNullException(nameof(shaftRotation));
        _yawRate = yawRate ?? throw new ArgumentNullException(nameof(yawRate));
        _distance = distance ?? throw new ArgumentNullException(nameof(distance));
        _contact = contact ?? throw new ArgumentNullException(nameof(contact));

        foreach (var configuration in configurations)
        {
            ValidateValues(configuration);
            var sensor = CreateSensor(configuration);
            if (!_sensors.TryAdd(configuration.Id, sensor))
            {
                throw new ArgumentException($"Duplicate sensor ID '{configuration.Id}'.", nameof(configurations));
            }
        }

        RefreshCatalog();
    }

    internal double Time => _time;

    public IReadOnlyList<SensorDescriptor> AvailableSensors { get; private set; } = Array.Empty<SensorDescriptor>();

    internal IReadOnlyList<SensorConfiguration> Configurations { get; private set; } = Array.Empty<SensorConfiguration>();

    public SensorMeasurement? ReadLatest(string id) =>
        _sensors.TryGetValue(id, out var sensor) && sensor.Configuration.Enabled ? sensor.Latest : null;

    internal void ValidateConfiguration(SensorConfiguration configuration)
    {
        ValidateValues(configuration);
        if (!_sensors.TryGetValue(configuration.Id, out var existing) ||
            configuration.GetType() != existing.Configuration.GetType())
        {
            throw new ArgumentException("Configuration must match an installed sensor's ID and type.", nameof(configuration));
        }
    }

    internal void Configure(SensorConfiguration configuration)
    {
        ValidateConfiguration(configuration);
        if (_sensors[configuration.Id].Configuration == configuration)
        {
            return;
        }

        _sensors[configuration.Id] = CreateSensor(configuration);
        RefreshCatalog();
    }

    internal void Advance(double delta)
    {
        if (!double.IsFinite(delta) || delta < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), "Simulation time must advance by a finite nonnegative step.");
        }

        if (delta == 0d)
        {
            return;
        }

        // Compensate for lost increments when many small physics steps are summed.
        double adjustedDelta = delta - _timeCorrection;
        double nextTime = _time + adjustedDelta;
        if (!double.IsFinite(nextTime))
        {
            throw new ArgumentOutOfRangeException(nameof(delta), "The accumulated simulation time must be finite.");
        }

        _timeCorrection = (nextTime - _time) - adjustedDelta;
        if (nextTime <= _time)
        {
            return;
        }

        _time = nextTime;
        foreach (var sensor in _sensors.Values)
        {
            sensor.Advance(_time);
        }
    }

    internal void Reset()
    {
        _time = 0d;
        _timeCorrection = 0d;
        foreach (var sensor in _sensors.Values)
        {
            sensor.Reset();
        }
    }

    private void RefreshCatalog()
    {
        Configurations = Array.AsReadOnly(_sensors.Values.Select(sensor => sensor.Configuration).ToArray());
        AvailableSensors = Array.AsReadOnly(Configurations.Where(configuration => configuration.Enabled)
            .Select(configuration => new SensorDescriptor(configuration.Id, configuration.Kind)).ToArray());
    }

    private SampledSensor CreateSensor(SensorConfiguration configuration) => configuration switch
    {
        EncoderConfiguration encoder =>
            new(encoder, new EncoderMeasurement(0d, SensorStatus.Pending, 0, 0, null),
                (time, previous) => SampleEncoder(encoder, time, (EncoderMeasurement)previous)),
        GyroscopeConfiguration gyro =>
            new(gyro, new GyroscopeMeasurement(0d, SensorStatus.Pending, 0d),
                (time, _) => SampleGyroscope(gyro, time)),
        DistanceConfiguration distance =>
            new(distance, new DistanceMeasurement(0d, SensorStatus.Pending, null),
                (time, _) => SampleDistance(distance, time)),
        ContactConfiguration contact =>
            new(contact, new ContactMeasurement(0d, SensorStatus.Pending, false),
                (time, _) => new ContactMeasurement(time, SensorStatus.Valid, _contact(contact))),
        _ => throw new ArgumentException("Unsupported sensor type.", nameof(configuration)),
    };

    private static void ValidateValues(SensorConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration.Id);
        if (!IsPositiveFinite(configuration.FrequencyHz) || !double.IsFinite(1d / configuration.FrequencyHz))
        {
            throw new ArgumentOutOfRangeException(nameof(configuration), "Sampling frequency must have a positive finite period.");
        }

        bool valid = configuration switch
        {
            EncoderConfiguration encoder => encoder.TicksPerRevolution > 0,
            GyroscopeConfiguration gyro => IsPositiveFinite(gyro.Range) && IsPositiveFinite(gyro.Resolution),
            DistanceConfiguration distance => IsFinite(distance.Position) && IsPositiveFinite(distance.Direction.LengthSquared()) &&
                IsPositiveFinite(distance.Range) && IsPositiveFinite(distance.Resolution),
            ContactConfiguration contact => IsFinite(contact.Position) && IsPositiveFinite(contact.Radius),
            _ => false,
        };

        if (!valid)
        {
            throw new ArgumentException($"Invalid configuration for sensor '{configuration.Id}'.", nameof(configuration));
        }
    }

    private EncoderMeasurement SampleEncoder(EncoderConfiguration configuration, double time, EncoderMeasurement previous)
    {
        double ticks = Math.Truncate(_shaftRotation(configuration.Id) / Math.Tau * configuration.TicksPerRevolution);
        if (!double.IsFinite(ticks) || ticks < long.MinValue || ticks >= (double)long.MaxValue)
        {
            return new EncoderMeasurement(time, SensorStatus.NoReturn, 0, 0, null);
        }

        long count = (long)ticks;
        if (previous.Status != SensorStatus.Valid)
        {
            return new EncoderMeasurement(time, SensorStatus.Valid, count, 0, null);
        }

        Int128 difference = (Int128)count - previous.Ticks;
        if (difference < long.MinValue || difference > long.MaxValue)
        {
            return new EncoderMeasurement(time, SensorStatus.NoReturn, 0, 0, null);
        }

        long deltaTicks = (long)difference;
        double angularVelocity = deltaTicks * (Math.Tau / configuration.TicksPerRevolution) / (time - previous.Time);
        return new EncoderMeasurement(time, SensorStatus.Valid, count, deltaTicks, angularVelocity);
    }

    private GyroscopeMeasurement SampleGyroscope(GyroscopeConfiguration configuration, double time)
    {
        double yawRate = _yawRate();
        if (!double.IsFinite(yawRate))
        {
            return new GyroscopeMeasurement(time, SensorStatus.NoReturn, 0d);
        }

        double limited = Math.Clamp(yawRate, -configuration.Range, configuration.Range);
        double value = Math.Clamp(Quantize(limited, configuration.Resolution), -configuration.Range, configuration.Range);
        SensorStatus status = yawRate == limited ? SensorStatus.Valid : SensorStatus.Saturated;
        return new GyroscopeMeasurement(time, status, value);
    }

    private DistanceMeasurement SampleDistance(DistanceConfiguration configuration, double time)
    {
        if (_distance(configuration) is not double distance || !double.IsFinite(distance) ||
            distance < 0d || distance > configuration.Range)
        {
            return new DistanceMeasurement(time, SensorStatus.NoReturn, null);
        }

        double value = Math.Clamp(Quantize(distance, configuration.Resolution), 0d, configuration.Range);
        return new DistanceMeasurement(time, SensorStatus.Valid, value);
    }

    private static double Quantize(double value, double resolution)
    {
        double units = value / resolution;
        return double.IsFinite(units) ? Math.Round(units, MidpointRounding.AwayFromZero) * resolution : value;
    }

    private static bool IsPositiveFinite(double value) => value > 0d && double.IsFinite(value);

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private sealed class SampledSensor(
        SensorConfiguration configuration,
        SensorMeasurement pending,
        Func<double, SensorMeasurement, SensorMeasurement> sample)
    {
        private const double PeriodTolerance = 1e-10;
        private readonly SensorMeasurement _pending = pending;
        private double _firstSampleTime;
        private double _nextPeriodIndex;

        internal SensorConfiguration Configuration { get; } = configuration;
        internal SensorMeasurement Latest { get; private set; } = pending;

        internal void Advance(double time)
        {
            if (!Configuration.Enabled)
            {
                return;
            }

            if (_nextPeriodIndex == 0d)
            {
                Latest = sample(time, Latest);
                _firstSampleTime = time;
                _nextPeriodIndex = 1d;
                return;
            }

            // Derive due periods from the initial sample so time spent waiting for a
            // physics tick does not shift later samples. Skip missed periods.
            double periods = (time - _firstSampleTime) * Configuration.FrequencyHz + PeriodTolerance;
            if (periods < _nextPeriodIndex)
            {
                return;
            }

            Latest = sample(time, Latest);
            _nextPeriodIndex = Math.Floor(periods) + 1d;
        }

        internal void Reset()
        {
            Latest = _pending;
            _firstSampleTime = 0d;
            _nextPeriodIndex = 0d;
        }
    }
}

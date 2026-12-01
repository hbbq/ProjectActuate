using System;
using System.Collections.Generic;
using System.Linq;
using ProjectActuate.Avm;
using ProjectActuate.RobotApi;

namespace ProjectActuate;

/// <summary>AVM robot ABI 1.0, implemented only through the robot contract.</summary>
public sealed class AvmRobotBus(IRobot robot, Func<bool>? canActuate = null) : IAvmBus
{
    private static readonly IReadOnlyDictionary<ushort, string> Ports = new Dictionary<ushort, string>
    {
        [0x01] = "motor.left", [0x02] = "motor.right",
        [0x10] = "encoder.left", [0x11] = "encoder.right", [0x20] = "gyro.yaw",
        [0x30] = "distance.front", [0x31] = "distance.rear",
        [0x40] = "contact.front", [0x41] = "contact.rear",
    };
    private const ushort Ok = 0, Incompatible = 1, Unavailable = 2, Pending = 3, NoReturn = 4,
        Invalid = 5, Stale = 6, Saturated = 7, BadArgument = 8, Busy = 9, UnknownOperation = 10;
    private const int TraceCapacity = 24;
    private readonly Dictionary<ushort, RobotMeasurement> _encoderLatches = [];
    private readonly Queue<string> _trace = [];
    private string? _lastTrace;
    private bool _direct;
    private long? _operation;

    public bool OwnsDrive => _direct || (_operation is long id && robot.ActiveOperation?.Id == id);
    public bool IsIssuingCommand { get; private set; }
    public IReadOnlyList<string> RecentCalls => _trace.ToArray();

    public ushort Read(ushort component, ushort property, out ushort status)
    {
        ushort value = ReadPort(component, property, out status);
        Trace($"IN {component:X4}:{property:X4} → {value:X4}  status {status}");
        return value;
    }

    private ushort ReadPort(ushort component, ushort property, out ushort status)
    {
        status = Incompatible;
        if (!Ports.TryGetValue(component, out string? id) || component is 1 or 2)
        {
            return 0;
        }

        bool supported = component is 0x10 or 0x11 ? property <= 8 : property == 0;
        if (!supported)
        {
            return 0;
        }

        RobotMeasurement measurement = robot.ReadSensor(id);
        if (measurement.Kind is null && measurement.Status == RobotMeasurementStatus.Unavailable)
        {
            return 0;
        }
        status = measurement.Status switch
        {
            RobotMeasurementStatus.Valid => Ok,
            RobotMeasurementStatus.Unavailable => Unavailable,
            RobotMeasurementStatus.Pending => Pending,
            RobotMeasurementStatus.NoReturn => NoReturn,
            RobotMeasurementStatus.Stale => Stale,
            RobotMeasurementStatus.Saturated => Saturated,
            _ => Invalid,
        };
        if (status is not (Ok or Saturated))
        {
            _encoderLatches.Remove(component);
            return 0;
        }

        string expectedKind = component switch
        {
            0x10 or 0x11 => RobotIds.Encoder,
            0x20 => RobotIds.Gyroscope,
            0x30 or 0x31 => RobotIds.Distance,
            _ => RobotIds.Contact,
        };
        if (measurement.Kind != expectedKind)
        {
            status = Incompatible;
            return 0;
        }

        if (expectedKind == RobotIds.Encoder)
        {
            if (property == 0 || !_encoderLatches.ContainsKey(component))
            {
                _encoderLatches[component] = measurement;
            }
            var latched = _encoderLatches[component];
            if (property < 8)
            {
                string key = property < 4 ? "ticks" : "delta_ticks";
                if (latched.Values.TryGetValue(key, out var item) && item.Integer is long count)
                {
                    return (ushort)(unchecked((ulong)count) >> (16 * (property % 4)));
                }
                status = Invalid;
                return 0;
            }
            return Number(latched, "angular_velocity_rad_s", true, ref status);
        }

        if (expectedKind == RobotIds.Gyroscope)
        {
            return Number(measurement, "angular_velocity_rad_s", true, ref status);
        }
        if (expectedKind == RobotIds.Distance)
        {
            return Number(measurement, "distance_m", false, ref status);
        }
        if (measurement.Values.TryGetValue("pressed", out var contact) && contact.Boolean is bool pressed)
        {
            return pressed ? (ushort)1 : (ushort)0;
        }

        status = Invalid;
        return 0;
    }

    public ushort Write(ushort component, ushort property, ushort value)
    {
        ushort status;
        if (component is not (1 or 2) || property != 0)
        {
            status = Incompatible;
        }
        else if (robot.Components.FirstOrDefault(item => item.Id == Ports[component] &&
            item.Kind == RobotIds.Motor) is not { } motor)
        {
            status = Incompatible;
        }
        else if (!motor.Availability.Available)
        {
            status = Unavailable;
        }
        else
        {
            short power = unchecked((short)value);
            if (power < -1000 || power > 1000)
            {
                status = BadArgument;
            }
            else
            {
                status = Submit(RobotIds.SetMotorPower, new()
                {
                    ["motor"] = RobotValue.FromText(Ports[component]),
                    ["power"] = RobotValue.FromNumber(power / 1000d),
                }, out _);
                _direct |= status == Ok;
            }
        }
        Trace($"OUT {component:X4}:{property:X4} = {unchecked((short)value)}  status {status}");
        return status;
    }

    public void SystemCall(ushort service, Span<ushort> registers)
    {
        ushort status = service switch
        {
            0 or 1 => ReadClock(service, registers),
            >= 0x10 and <= 0x17 => SubmitMotion(service, registers),
            0x18 => Poll(registers),
            0x19 => Cancel(registers),
            _ => Incompatible,
        };
        registers[7] = status;
        Trace($"SYS {service:X4}  status {status}  R0={registers[0]:X4} R4={registers[4]:X4}");
    }

    private ushort ReadClock(ushort service, Span<ushort> registers)
    {
        RobotTime now = robot.Time;
        if (!double.IsFinite(now.Seconds) || now.Seconds < 0 || now.Epoch < 0)
        {
            return Invalid;
        }
        double milliseconds = Math.Floor(now.Seconds * 1000 + 1e-8);
        if (service == 0 && milliseconds >= 18446744073709551616d)
        {
            return Saturated;
        }
        Pack(service == 0 ? (ulong)milliseconds : (ulong)now.Epoch, registers);
        return Ok;
    }

    private ushort SubmitMotion(ushort service, Span<ushort> registers)
    {
        string command = service switch
        {
            0x10 => RobotIds.DriveFor, 0x11 => RobotIds.TurnFor, 0x12 => RobotIds.DriveDistance,
            0x13 => RobotIds.TurnAngle, 0x14 => RobotIds.DriveUntilDistance, 0x15 => RobotIds.DriveUntilContact,
            0x16 => RobotIds.Wait, _ => RobotIds.Stop,
        };
        if (service == 0x17 && robot.ActiveOperation is { } active && _operation != active.Id)
        {
            return Busy;
        }
        var arguments = new Dictionary<string, RobotValue>();
        if (service is not (0x16 or 0x17))
        {
            arguments["power"] = RobotValue.FromNumber(unchecked((short)registers[1]) / 1000d);
        }
        if (service is 0x10 or 0x11 or 0x16)
        {
            arguments["duration_s"] = RobotValue.FromNumber(registers[0] / 1000d);
        }
        if (service is >= 0x12 and <= 0x15 && registers[2] != 0)
        {
            arguments["timeout_s"] = RobotValue.FromNumber(registers[2] / 1000d);
        }
        if (service is 0x12 or 0x13)
        {
            arguments[service == 0x12 ? "distance_m" : "angle_rad"] =
                RobotValue.FromNumber(unchecked((short)registers[0]) / 1000d);
            if (registers[3] != 0)
            {
                arguments["no_progress_s"] = RobotValue.FromNumber(registers[3] / 1000d);
            }
        }
        if (service is 0x14 or 0x15)
        {
            ushort port = service == 0x14 ? registers[3] : registers[0];
            bool compatible = service == 0x14 ? port is 0x30 or 0x31 : port is 0x40 or 0x41;
            if (!compatible || !Ports.TryGetValue(port, out string? sensor))
            {
                return Incompatible;
            }
            arguments["sensor"] = RobotValue.FromText(sensor);
        }
        if (service == 0x14)
        {
            arguments["threshold_m"] = RobotValue.FromNumber(registers[0] / 1000d);
        }

        ushort status = Submit(command, arguments, out long? id);
        if (status == Ok && id is long accepted)
        {
            _direct = false;
            _operation = robot.ActiveOperation?.Id == accepted ? accepted : null;
            Pack((ulong)accepted, registers);
        }
        return status;
    }

    private ushort Submit(string command, Dictionary<string, RobotValue> arguments, out long? id)
    {
        id = null;
        if (canActuate?.Invoke() == false)
        {
            return Busy;
        }
        IsIssuingCommand = true;
        try
        {
            var result = robot.Submit(new(command, arguments));
            id = result.OperationId;
            return result.Accepted ? Ok : Code(result.Code);
        }
        finally
        {
            IsIssuingCommand = false;
        }
    }

    private ushort Poll(Span<ushort> registers)
    {
        if (Unpack(registers) is not long id || robot.GetOperation(id) is not { } operation)
        {
            return UnknownOperation;
        }

        registers[4] = operation.Status switch
        {
            RobotOperationStatus.Running => 1, RobotOperationStatus.Completed => 2,
            RobotOperationStatus.Cancelled => 3, RobotOperationStatus.Blocked => 4,
            RobotOperationStatus.TimedOut => 5, RobotOperationStatus.Failed => 6, _ => 0,
        };
        registers[5] = operation.Progress is double progress && double.IsFinite(progress)
            ? (ushort)Math.Round(Math.Clamp(progress, 0, 1) * 1000) : ushort.MaxValue;
        registers[6] = double.IsFinite(operation.ElapsedSeconds)
            ? (ushort)Math.Clamp(Math.Floor(operation.ElapsedSeconds * 1000 + 1e-8), 0, ushort.MaxValue) : (ushort)0;
        return Ok;
    }

    private ushort Cancel(Span<ushort> registers)
    {
        if (Unpack(registers) is not long id || robot.GetOperation(id) is null)
        {
            return UnknownOperation;
        }
        if (_operation != id || robot.ActiveOperation?.Id != id)
        {
            return Busy;
        }
        IsIssuingCommand = true;
        try
        {
            RobotValidation cancelled = robot.Cancel(id);
            if (cancelled.IsValid)
            {
                _operation = null;
            }
            return cancelled.IsValid ? Ok : Code(cancelled.Code);
        }
        finally
        {
            IsIssuingCommand = false;
        }
    }

    internal void ReleaseDrive(string reason, bool transferred = false)
    {
        bool direct = _direct;
        long? operation = _operation;
        _direct = false;
        _operation = null;
        if (!transferred)
        {
            IsIssuingCommand = true;
            try
            {
                if (operation is long id && robot.ActiveOperation?.Id == id)
                {
                    robot.Cancel(id);
                }
                else if (direct && robot.ActiveOperation is null)
                {
                    robot.Submit(new(RobotIds.Stop, new Dictionary<string, RobotValue>()));
                }
            }
            finally
            {
                IsIssuingCommand = false;
            }
        }
        if (direct || operation is not null)
        {
            Trace(reason);
        }
    }

    internal void ResetSamples() => _encoderLatches.Clear();

    private void Trace(string message)
    {
        if (message == _lastTrace)
        {
            return;
        }
        _lastTrace = message;
        _trace.Enqueue(message);
        if (_trace.Count > TraceCapacity)
        {
            _trace.Dequeue();
        }
    }

    private static ushort Number(RobotMeasurement measurement, string key, bool signed, ref ushort status)
    {
        if (!measurement.Values.TryGetValue(key, out var item))
        {
            status = key == "angular_velocity_rad_s" && measurement.Kind == RobotIds.Encoder ? Pending : Invalid;
            return 0;
        }
        if (item.Number is not double number || !double.IsFinite(number))
        {
            status = Invalid;
            return 0;
        }
        if (!signed && number < 0)
        {
            status = Invalid;
            return 0;
        }
        double rounded = Math.Round(number * 1000, MidpointRounding.AwayFromZero);
        int minimum = signed ? short.MinValue : 0;
        int maximum = signed ? short.MaxValue : ushort.MaxValue;
        double clipped = Math.Clamp(rounded, minimum, maximum);
        if (clipped != rounded)
        {
            status = Saturated;
        }
        return unchecked((ushort)(int)clipped);
    }

    private static ushort Code(string code) => code switch
    {
        "busy" or "not_running" => Busy,
        "unavailable" => Unavailable,
        "unsupported_command" => Incompatible,
        "unknown_operation" => UnknownOperation,
        _ => BadArgument,
    };

    private static void Pack(ulong value, Span<ushort> registers)
    {
        for (int index = 0; index < 4; index++)
        {
            registers[index] = (ushort)(value >> (index * 16));
        }
    }

    private static long? Unpack(ReadOnlySpan<ushort> registers)
    {
        ulong value = (ulong)registers[0] | ((ulong)registers[1] << 16) |
            ((ulong)registers[2] << 32) | ((ulong)registers[3] << 48);
        return value is > 0 and <= long.MaxValue ? (long)value : null;
    }
}

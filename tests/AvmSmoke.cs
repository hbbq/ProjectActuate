using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ProjectActuate.Avm;
using ProjectActuate.RobotApi;
using static ProjectActuate.ContractTests.RobotContractChecks;

namespace ProjectActuate;

public partial class AvmSmoke : Node
{
    private static readonly byte[] MotorHold =
    [
        0x11, 0, 1, 0, 0x11, 1, 0, 0, 0x11, 2, 0xc2, 1,
        0x71, 0, 1, 2, 0x11, 0, 2, 0, 0x71, 0, 1, 2,
        0x40, 0x18, 0,
    ];

    private Arena _arena = null!;
    private RigidBody3D _robot = null!;
    private Vector3 _spawn;

    private AvmLaboratory Laboratory => _arena.Avm;
    private AvmCpu Cpu => Laboratory.Cpu;

    public override async void _Ready()
    {
        try
        {
            _arena = GetNode<Arena>("Arena");
            _arena.KeyboardControlEnabled = false;
            _robot = _arena.GetNode<RigidBody3D>("Robot");
            _spawn = _robot.GlobalPosition;

            AvmBusChecks.Run();
            CheckHostStatusBoundary();
            await CheckDemoProgramResults();
            await CheckSensorControlledApproach();
            await CheckFirmwarePolling();
            await CheckOwnershipAndLifecycle();
            await new AvmDebugChecks(this, _arena).Run();
            GD.Print("AVM integration smoke test passed.");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PushError($"AVM integration smoke test failed: {exception.Message}");
            GetTree().Quit(1);
        }
    }

    private void CheckHostStatusBoundary()
    {
        var bus = new AvmRobotBus(_arena.Robot);
        Require(bus.Read(0x10, 0, out ushort pending) == 0 && pending == 3,
            "An encoder without a sample should return Pending.");
        Require(bus.Read(0x7fff, 0, out ushort unsupported) == 0 && unsupported == 1 &&
            bus.Read(0x30, 2, out ushort property) == 0 && property == 1 && bus.Write(0x30, 0, 500) == 1,
            "Unknown ports and unsupported read/write properties should return Incompatible without output.");
        Require(bus.Write(1, 0, 1001) == 8,
            "Motor power beyond its signed permille bound should be rejected.");
        Require(new AvmRobotBus(_arena.Robot, () => false).Write(1, 0, 500) == 9,
            "A command from an inactive drive owner should report Busy.");
        Span<ushort> registers = stackalloc ushort[8];
        registers.Clear();
        bus.SystemCall(0x18, registers);
        Require(registers[7] == 10, "Polling operation ID zero should report UnknownOperation.");
        bus.SystemCall(0xff, registers);
        Require(registers[7] == 1, "An unknown service should report Incompatible.");
        RequireNeutral();
        GD.Print("PASS AVM ABI pending, incompatible, invalid argument, Busy, and unknown operation statuses.");
    }

    private async Task CheckDemoProgramResults()
    {
        var programs = new[]
        {
            ("Arithmetic", 0, 60),
            ("Counting loop", 0, 5),
            ("Conditional branch", 2, 1),
            ("Memory round trip", 1, 0xbeef),
            ("Stack frame", 3, 0x1234),
            ("Indirect subroutine", 0, 1),
            ("Stack and subroutine", 1, 7),
        };
        foreach (var (name, register, value) in programs)
        {
            StartDemo(name);
            await WaitForStop();
            Require(Cpu.GetRegister(register) == value, $"{name} produced the wrong register value.");
        }

        Require(Cpu.GetRegister(0) == 8 && Cpu.SP == 65534,
            "The bundled subroutine should return with its stack balanced.");
        await ResetAndSettle();
        StartDemo("Read front range");
        await WaitForStop();
        Require(Cpu.GetRegister(0) is > 2800 and < 3000 && Cpu.GetRegister(7) == 0,
            "The bundled read demo should return the crate range in millimetres.");

        await ResetAndSettle();
        StartDemo("Motor pulse");
        await WaitForStop();
        Require(_spawn.Z - _robot.GlobalPosition.Z > 0.1f && Cpu.GetRegister(7) == 0,
            "The motor pulse should move the chassis and stop at its robot-time deadline.");
        RequireNeutral();
        GD.Print("PASS arithmetic, loop, branch, memory, stack, range read, and robot-time motor demos.");
    }

    private async Task CheckSensorControlledApproach()
    {
        await ResetAndSettle();
        StartDemo("Sensor approach");
        await WaitForStop();
        Require(Cpu.GetRegister(0) is > 0 and <= 800 && Cpu.GetRegister(7) == 0 &&
            _spawn.Z - _robot.GlobalPosition.Z > 1f,
            "Sensor-controlled bytecode should acquire a range and reach its stopping threshold.");
        float sensorTravel = _spawn.Z - _robot.GlobalPosition.Z;
        RequireNeutral();

        var config = (DistanceConfiguration)_arena.SensorConfigurations.Single(sensor => sensor.Id == "distance.front");
        _arena.RequestSensorConfiguration(config with { Enabled = false });
        await ResetAndSettle();
        StartDemo("Sensor approach");
        await WaitForStop();
        Require(Cpu.GetRegister(7) == 2 && _robot.GlobalPosition.DistanceTo(_spawn) < 0.08f,
            "The same image should halt without driving if its sensor is unavailable.");
        RequireNeutral();
        _arena.RequestSensorConfiguration(config);

        await ResetAndSettle();
        _arena.RequestSensorConfiguration(config with { Range = 1 });
        await WaitForTicks(10);
        StartDemo("Read front range");
        await WaitForStop();
        Require(Cpu.GetRegister(7) == 4 && Cpu.GetRegister(0) == 0,
            "A range with no return should provide a distinct status and no invented measurement.");
        _arena.RequestSensorConfiguration(config);
        GD.Print($"PASS bytecode range-dependent behavior. Measured approach traveled {sensorTravel:F2} m; unavailable sensor caused no drive.");
    }

    private async Task CheckFirmwarePolling()
    {
        await ResetAndSettle();
        StartDemo("Firmware timed drive");
        await WaitForTicks(10);
        var active = _arena.Robot.ActiveOperation;
        Require(Cpu.Status == AvmStatus.Running && Cpu.GetRegister(4) == 1 && Cpu.GetRegister(7) == 0 &&
            active is { CommandId: RobotIds.DriveFor, Status: RobotOperationStatus.Running } &&
            (ulong)active.Id == RegisterWords(0),
            "Bytecode should retain a 64-bit operation ID and observe it running asynchronously.");
        long id = active!.Id;

        await WaitForStop();
        var finished = _arena.Robot.GetOperation(id);
        Require(finished is { Status: RobotOperationStatus.Completed } &&
            finished.ElapsedSeconds >= 0.99 && Cpu.GetRegister(4) == 2 && Cpu.GetRegister(7) == 0 &&
            _spawn.Z - _robot.GlobalPosition.Z > 0.25f,
            "Polling should observe firmware completion on robot time before the program halts.");
        RequireNeutral();

        await ResetAndSettle();
        StartDemo("Firmware timed drive");
        await WaitForTicks(10);
        id = _arena.Robot.ActiveOperation?.Id ?? throw new InvalidOperationException("Missing AVM-owned operation.");
        Laboratory.Pause();
        Require(Cpu.Status == AvmStatus.Paused && _arena.Robot.ActiveOperation is null &&
            _arena.Robot.GetOperation(id)?.Status == RobotOperationStatus.Cancelled,
            "Pausing the processor should release its active firmware operation.");
        RequireNeutral();
        GD.Print($"PASS AVM SYS asynchronous submit/poll and pause cancellation. Completed firmware operation in {finished!.ElapsedSeconds:F2} robot seconds.");
    }

    private async Task CheckOwnershipAndLifecycle()
    {
        await ResetAndSettle();
        Laboratory.CyclesPerSecond = 60;
        Start([0x40, 0, 0]);
        await WaitForTicks(30);
        Require(Cpu.Cycles is >= 29 and <= 30 && Cpu.Cycles == Cpu.Instructions,
            "The running processor should use its configured physics-time cycle budget.");
        Laboratory.Pause();
        ulong pausedCycles = Cpu.Cycles;
        await WaitForTicks(10);
        Require(Cpu.Cycles == pausedCycles, "A paused CPU must not spend any cycles.");
        Laboratory.CyclesPerSecond = 1200;

        await ResetAndSettle();
        Start(MotorHold);
        await WaitForTicks(5);
        Require(ClaimsPower(0.45f), "Bytecode should acquire both motors using OUT.");
        Laboratory.Pause();
        RequireNeutral();

        Require(Laboratory.Load([0x71, 0, 1, 2, 0x01]) && Cpu.TrySetRegister(0, 1) &&
            Cpu.TrySetRegister(2, 450) && Laboratory.Step() && Cpu.Cycles == 2 && Cpu.GetRegister(7) == 0,
            "Single-step should execute one bus write without accumulating run budget.");
        RequireNeutral();

        Start([.. MotorHold.AsSpan(0, 24), 0xff]);
        await WaitForStop(AvmStatus.Faulted);
        Require(Cpu.Fault is { Code: AvmFaultCode.InvalidOpcode, PC: 24 },
            "An invalid opcode should trap at its byte address after earlier bus writes.");
        RequireNeutral();

        _arena.KeyboardControlEnabled = true;
        await ResetAndSettle();
        Start(MotorHold);
        await WaitForTicks(5);
        Require(ClaimsPower(0.45f), "AVM should own drive before keyboard takeover.");
        SendKey(Key.A, true);
        try
        {
            await WaitForTicks(4);
            Require(Cpu.Status == AvmStatus.Paused &&
                _arena.Motors.Left.Command < -0.5f && _arena.Motors.Right.Command > 0.5f,
                "Nonzero keyboard input should pause the AVM owner and take its drive output.");
        }
        finally
        {
            SendKey(Key.A, false);
        }

        _arena.KeyboardControlEnabled = false;
        await ResetAndSettle();
        Start(MotorHold);
        await WaitForTicks(5);
        Require(ClaimsPower(0.45f), "AVM should own drive before arena reset.");
        _arena.RequestReset();
        await WaitForTicks(8);
        Require(Cpu.Status == AvmStatus.Paused && Cpu.PC == 0 && Cpu.Cycles == 0 &&
            Cpu.GetRegister(0) == 0 && Cpu.ReadMemory(0) == MotorHold[0] &&
            _robot.GlobalPosition.DistanceTo(_spawn) < 0.08f,
            "Arena reset should clear CPU state and restore the chassis while preserving RAM.");
        RequireNeutral();
        Laboratory.Reset();
        Require(Cpu.Status == AvmStatus.Paused && Cpu.PC == 0 && Cpu.Fault is null,
            "Processor reset should retain a ready paused image.");
        GD.Print("PASS AVM cycle budgets, step, safe pause/halt/fault/reset, and keyboard ownership transfer.");
    }

    private ulong RegisterWords(int first) =>
        (ulong)Cpu.GetRegister(first) | ((ulong)Cpu.GetRegister(first + 1) << 16) |
        ((ulong)Cpu.GetRegister(first + 2) << 32) | ((ulong)Cpu.GetRegister(first + 3) << 48);

    private bool ClaimsPower(float power) =>
        Math.Abs(_arena.Motors.Left.Command - power) < 0.01f &&
        Math.Abs(_arena.Motors.Right.Command - power) < 0.01f;

    private void RequireNeutral() => Require(ClaimsPower(0), "AVM release should neutralize both motors.");

    private void StartDemo(string name)
    {
        var demo = AvmDemos.All.Single(item => item.Name == name);
        Require(AvmDemos.TryParseHex(demo.Hex, out byte[] bytes), $"Demo {name} has malformed hex.");
        Start(bytes);
    }

    private void Start(byte[] bytes)
    {
        Require(Laboratory.Load(bytes) && Laboratory.Run(), "The bytecode image should load and run.");
    }

    private async Task WaitForStop(AvmStatus expected = AvmStatus.Halted)
    {
        for (int tick = 0; tick < 420 && Cpu.Status == AvmStatus.Running; tick++)
        {
            await WaitForTicks(1);
        }
        Require(Cpu.Status == expected,
            $"Processor expected {expected}, got {Cpu.Status} at PC 0x{Cpu.PC:X4}. {Cpu.Fault?.Message}");
    }

    private async Task ResetAndSettle()
    {
        _arena.RequestReset(DriveParameters.Default);
        await WaitForTicks(20);
    }

    private async Task WaitForTicks(int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    internal static void SendKey(Key key, bool pressed)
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

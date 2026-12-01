using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ProjectActuate.Avm;
using ProjectActuate.RobotApi;
using static ProjectActuate.ContractTests.RobotContractChecks;

namespace ProjectActuate;

internal sealed class AvmDebugChecks(Node test, Arena arena)
{
    private const double PhysicsStep = 1.0 / 60;
    private static readonly byte[] MotorHold = DemoBytes("Debug motor hold");

    private RigidBody3D RobotBody => arena.GetNode<RigidBody3D>("Robot");
    private RigidBody3D Crate => arena.GetNode<RigidBody3D>("Crate");
    private AvmLaboratory Laboratory => arena.Avm;
    private AvmCpu Cpu => Laboratory.Cpu;
    private IRobot Robot => arena.Robot;

    internal async Task Run()
    {
        try
        {
            await CheckDirectDriveFreeze();
            await CheckInstructionIo();
            await CheckFirmwareFreezeAndStop();
            await CheckResetVersusReload();
            await CheckInterruptedEquivalence();
        }
        finally
        {
            arena.ResumeSimulation();
        }
    }

    private async Task CheckDirectDriveFreeze()
    {
        arena.KeyboardControlEnabled = true;
        var encoder = (EncoderConfiguration)arena.SensorConfigurations.Single(sensor => sensor.Id == "encoder.left");
        arena.RequestSensorConfiguration(encoder with { FrequencyHz = 60 });
        await ResetAndSettle();
        Require(!arena.DebugStepInstruction() && !arena.DebugStepSimulation(false),
            "Debug stepping should be available only while the simulation is frozen.");

        Crate.ApplyCentralImpulse(Vector3.Right * (3f * Crate.Mass));
        Start(MotorHold);
        await WaitPhysics(24);
        Require(OwnsPower(0.45f) && RobotBody.LinearVelocity.Length() > 0.1f &&
            Crate.LinearVelocity.Length() > 0.1f, "Both bodies should be moving before the freeze.");

        arena.DebugPause();
        await WaitFrames(4);
        var frozen = World();
        var processor = Processor();
        AvmSmoke.SendKey(Key.A, true);
        try
        {
            await WaitFrames(12);
            Require(arena.IsDebugPaused && !arena.IsSimulationStepPending && World() == frozen && Processor() == processor,
                "Frozen world should retain body state, motor state, robot time, sensors and processor state despite live key input.");
        }
        finally
        {
            AvmSmoke.SendKey(Key.A, false);
        }
        Require(OwnsPower(0.45f) && arena.DriveOwner == "AVM", "Freeze should preserve latched direct output and control ownership.");

        Require(arena.DebugStepInstruction() && Cpu.Instructions == processor.Instructions + 1 &&
            Cpu.Cycles == processor.Cycles + 1 && Cpu.Status == processor.Status,
            "Debug instruction step should retire one loop instruction and preserve its running intent.");
        Require(World() == frozen && OwnsPower(0.45f),
            "An instruction step must not advance robot time or release an existing actuator output.");
        processor = Processor();
        await StepSimulation(executeCpu: false);
        var stepped = World();
        Require(TickElapsed(frozen.Time, stepped.Time) && Processor() == processor &&
            stepped.Encoder is { } latest && frozen.Encoder is { } previous &&
            Near(latest.Time - previous.Time, PhysicsStep) &&
            stepped.Position.DistanceTo(frozen.Position) > 0.0001f &&
            stepped.CratePosition.DistanceTo(frozen.CratePosition) > 0.0001f &&
            stepped.Left.ShaftRotation > frozen.Left.ShaftRotation,
            "A simulation-only step should advance exactly one physical/sensor step and spend no CPU cycles.");
        await WaitFrames(6);
        Require(World() == stepped && Processor() == processor,
            "The simulation must refreeze without leaking a second tick.");

        await StepSimulation(executeCpu: true);
        Require(TickElapsed(stepped.Time, Robot.Time) && Cpu.Instructions > processor.Instructions &&
            Cpu.Cycles > processor.Cycles && OwnsPower(0.45f),
            "A simulation step with AVM enabled should include one normal CPU slice and preserve ownership.");

        arena.ResumeSimulation();
        await WaitPhysics(4);
        Require(!arena.IsDebugPaused && Robot.Time.Seconds > stepped.Time.Seconds + PhysicsStep &&
            OwnsPower(0.45f), "Resuming should continue the same processor and drive run.");
        Laboratory.Pause();
        RobotTime suspendedAt = Robot.Time;
        ulong suspendedCycles = Cpu.Cycles;
        await WaitPhysics(3);
        Require(OwnsPower(0) && Cpu.Status == AvmStatus.Paused && Cpu.Cycles == suspendedCycles &&
            Robot.Time.Seconds > suspendedAt.Seconds,
            "Safe AVM suspension should release direct output and leave the arena clock running.");
        Start(MotorHold);
        await WaitPhysics(3);
        Require(OwnsPower(0.45f), "The running processor should reacquire drive before the emergency stop.");
        RobotTime stoppedAt = Robot.Time;
        arena.EmergencyStop();
        ulong stoppedCycles = Cpu.Cycles;
        await WaitPhysics(3);
        Require(!arena.IsDebugPaused && Robot.Time.Seconds > stoppedAt.Seconds && OwnsPower(0) &&
            Cpu.Status == AvmStatus.Paused && Cpu.Cycles == stoppedCycles,
            "Emergency Stop should release running AVM direct drive while the world keeps advancing.");

        arena.RequestSensorConfiguration(encoder);
        arena.KeyboardControlEnabled = false;
        GD.Print("PASS frozen processor/world/robot time, one instruction, exact Jolt and sensor step, resume, and running emergency stop.");
    }

    private async Task CheckInstructionIo()
    {
        await ResetAndSettle();
        arena.DebugPause();
        await WaitFrames(4);
        Require(Laboratory.Load([0x71, 0, 1, 2, 0x72, 0, 0, 0x01]) &&
            Cpu.TrySetRegister(0, 1) && Cpu.TrySetRegister(2, 450),
            "Paused bytecode fixture should load and accept register edits.");
        RobotTime frozenTime = Robot.Time;
        Vector3 position = RobotBody.GlobalPosition;

        Require(arena.DebugStepInstruction() && Cpu.Cycles == 2 && Cpu.GetRegister(7) == 0 &&
            arena.Motors.Left.Command > 0.4f && arena.Motors.Right.Command == 0 &&
            Robot.Time == frozenTime && RobotBody.GlobalPosition == position,
            "Debug OUT may issue hardware power without stepping the chassis or simulation clock.");
        Require(arena.DebugStepInstruction() && Cpu.GetRegister(7) == 0 &&
            RegisterWords() == (ulong)Math.Floor(frozenTime.Seconds * 1000 + 1e-8),
            "Debug SYS clock should observe exactly the frozen robot time.");
        Require(arena.DebugStepInstruction() && Cpu.Status == AvmStatus.Halted &&
            arena.Motors.Left.Command > 0.4f && Robot.Time == frozenTime,
            "Debug stepping through HALT should leave output retained at the frozen boundary.");
        Laboratory.Pause();
        Require(OwnsPower(0) && arena.IsDebugPaused, "Suspension while frozen should explicitly release retained output.");
        GD.Print("PASS debugger bus effects and HALT inspectability at a frozen simulation timestamp.");
    }

    private async Task CheckFirmwareFreezeAndStop()
    {
        await ResetAndSettle();
        arena.DebugPause();
        await WaitFrames(4);
        var frozenTime = Robot.Time;
        Require(Laboratory.Load(DemoBytes("Debug firmware hold")) && arena.DebugStepInstruction() &&
            arena.DebugStepInstruction() && arena.DebugStepInstruction() && Cpu.GetRegister(7) == 0,
            "The debugger should step through both MOVI instructions and the firmware startup SYS.");
        var operation = Robot.ActiveOperation ?? throw new InvalidOperationException("The frozen SYS did not start a motion.");
        Require(operation.StartedAt == frozenTime && operation.ElapsedSeconds == 0 &&
            (ulong)operation.Id == RegisterWords() && Robot.Time == frozenTime,
            "A debug SYS should create an operation ID at the current robot time without advancing its deadline.");
        var processor = Processor();
        await WaitFrames(12);
        Require(Robot.ActiveOperation == operation && Robot.Time == frozenTime && Processor() == processor &&
            OwnsPower(0.45f), "Frozen firmware should retain its ID, elapsed time, motor output and CPU state.");

        await StepSimulation(executeCpu: false);
        var updated = Robot.ActiveOperation;
        Require(updated is { Status: RobotOperationStatus.Running } && updated.Id == operation.Id &&
            Near(updated.ElapsedSeconds - operation.ElapsedSeconds, PhysicsStep) &&
            TickElapsed(frozenTime, Robot.Time) && Processor() == processor,
            "A simulation-only step should advance the live firmware once without running AVM.");
        arena.ResumeSimulation();
        await WaitPhysics(6);
        Require(Robot.ActiveOperation is { } resumed && resumed.Id == operation.Id &&
            resumed.ElapsedSeconds > PhysicsStep && Cpu.Status == AvmStatus.Paused && Processor() == processor,
            "Resuming the world should extend the same firmware operation without automatically running a manually-stepped CPU.");
        arena.DebugPause();
        await WaitFrames(3);
        Laboratory.Pause();
        Require(Robot.ActiveOperation is null && Robot.GetOperation(operation.Id)?.Status == RobotOperationStatus.Cancelled &&
            Cpu.Status == AvmStatus.Paused && arena.IsDebugPaused && OwnsPower(0),
            "Suspend should be safe even while the AVM-owned motion is frozen.");

        await ResetAndSettle();
        Start([0x40, 0, 0]);
        long independent = Submit(Robot, Command(RobotIds.DriveFor,
            ("duration_s", RobotValue.FromNumber(2)), ("power", RobotValue.FromNumber(0.55))));
        await WaitPhysics(5);
        arena.DebugPause();
        await WaitFrames(3);
        frozenTime = Robot.Time;
        ulong cycles = Cpu.Cycles;
        Require(Cpu.Status == AvmStatus.Running, "An independent firmware operation can run alongside a read-only CPU.");
        arena.KeyboardControlEnabled = true;
        AvmSmoke.SendKey(Key.W, true);
        try
        {
            arena.EmergencyStop();
            Require(Robot.ActiveOperation is null && Robot.GetOperation(independent) is
                    { Status: RobotOperationStatus.Cancelled, Code: "stopped" } &&
                arena.IsDebugPaused && Robot.Time == frozenTime && OwnsPower(0) &&
                Cpu.Status == AvmStatus.Paused && Cpu.Cycles == cycles,
                "Emergency Stop should neutralize an independently owned operation while leaving the world frozen.");
            arena.ResumeSimulation();
            await WaitPhysics(3);
            Require(OwnsPower(0), "A drive key held at Emergency Stop must not immediately take control on resume.");
        }
        finally
        {
            AvmSmoke.SendKey(Key.W, false);
        }

        await WaitPhysics(3);
        AvmSmoke.SendKey(Key.W, true);
        try
        {
            await WaitPhysics(3);
            Require(OwnsPower(1), "Keyboard control should be available on a fresh press after neutral input.");
        }
        finally
        {
            AvmSmoke.SendKey(Key.W, false);
            arena.KeyboardControlEnabled = false;
        }
        GD.Print("PASS frozen SYS startup, retained operation ID across tick and resume, safe suspend and independent emergency stop.");
    }

    private async Task CheckResetVersusReload()
    {
        await ResetAndSettle();
        byte[] source = DemoBytes("Reset and reload");
        Require(Laboratory.Load(source), "Reset/reload test image should load.");
        source[0] = 0xff;
        long independent = Submit(Robot, Command(RobotIds.DriveFor,
            ("duration_s", RobotValue.FromNumber(2)), ("power", RobotValue.FromNumber(0.55))));
        arena.DebugPause();
        await WaitFrames(3);
        Require(arena.DebugStepInstruction() && Cpu.GetRegister(0) == 1 && arena.DebugStepInstruction() &&
            Cpu.ReadMemory(0) == 0x01 && Cpu.TryWriteMemory(100, 0x19),
            "The self-modifying demo should patch executable RAM before a developer edits data RAM.");
        RobotTime frozenTime = Robot.Time;
        Laboratory.Reset();
        Require(Cpu.PC == 0 && Cpu.Cycles == 0 && Cpu.GetRegister(0) == 0 &&
            Cpu.ReadMemory(0) == 0x01 && Cpu.ReadMemory(100) == 0x19 &&
            arena.IsDebugPaused && Robot.Time == frozenTime && Robot.ActiveOperation?.Id == independent,
            "CPU Reset should clear CPU state and retain modified RAM without advancing robot time.");

        Require(Laboratory.Reload() && Cpu.PC == 0 && Cpu.Cycles == 0 &&
            Cpu.ReadMemory(0) == 0x11 && Cpu.ReadMemory(100) == 0 &&
            arena.IsDebugPaused && Robot.Time == frozenTime && Robot.ActiveOperation?.Id == independent,
            "Reload should recover the original owned image, independent of the caller buffer and modified RAM.");

        Require(Cpu.TryWriteMemory(0, 0x00) && Cpu.TryWriteMemory(100, 0x31),
            "The next arena reset should have mutated RAM to preserve.");
        long epoch = Robot.Time.Epoch;
        arena.RequestReset();
        for (int frame = 0; frame < 60 && Robot.Time.Epoch == epoch; frame++)
        {
            await WaitFrames(1);
        }

        Require(arena.IsDebugPaused && Robot.Time.Epoch > epoch && Near(Robot.Time.Seconds, 0) &&
            Cpu.Status == AvmStatus.Paused && Cpu.PC == 0 && Cpu.ReadMemory(0) == 0x00 &&
            Cpu.ReadMemory(100) == 0x31 && OwnsPower(0) &&
            Robot.GetOperation(independent) is { Status: RobotOperationStatus.Cancelled, Code: "reset" },
            "Arena reset should restart the experiment in the frozen mode and retain processor RAM.");
        GD.Print("PASS CPU Reset preserves modified RAM, Reload restores the source image, Arena Reset preserves frozen mode.");
    }

    private async Task CheckInterruptedEquivalence()
    {
        Laboratory.CyclesPerSecond = 67;
        await ResetAndSettle();
        double referenceStart = Robot.Time.Seconds;
        Start(MotorHold);
        await WaitPhysics(70);
        var uninterrupted = Processor();
        var reference = World();
        Require(uninterrupted.Cycles == 78 && OwnsPower(0.45f),
            $"Reference trajectory should spend 78 funded cycles, got {uninterrupted.Cycles}.");

        await ResetAndSettle();
        double interruptedStart = Robot.Time.Seconds;
        Start(MotorHold);
        await WaitPhysics(68);
        arena.DebugPause();
        ulong frameBefore = Engine.GetProcessFrames();
        await WaitFrames(8);
        ulong frozenFrames = Engine.GetProcessFrames() - frameBefore;
        ulong before = Cpu.Cycles;
        await StepSimulation(executeCpu: true);
        Require(before == 75 && Cpu.Cycles - before == 2,
            "Freezing must preserve fractional credit for the next scheduled slice.");
        RobotTime afterStep = Robot.Time;
        arena.ResumeSimulation();
        for (int tick = 0; tick < 3 && Robot.Time == afterStep; tick++)
        {
            await WaitPhysics(1);
        }

        var interrupted = Processor();
        var actual = World();
        Require(TickElapsed(afterStep, actual.Time) && uninterrupted == interrupted,
            "Resuming for the same number of ticks should preserve the full CPU state.");
        double timeDifference = (actual.Time.Seconds - interruptedStart) - (reference.Time.Seconds - referenceStart);
        float poseDifference = actual.Position.DistanceTo(reference.Position);
        float speedDifference = actual.Velocity.DistanceTo(reference.Velocity);
        double shaftDifference = Math.Abs(actual.Left.ShaftRotation - reference.Left.ShaftRotation);
        Require(Near(timeDifference, 0) && poseDifference < 0.04f && speedDifference < 0.08f && shaftDifference < 0.3,
            $"Interrupted trajectories should agree at equal elapsed time. Time={timeDifference:F4}s, " +
            $"pose={poseDifference:F4}m, speed={speedDifference:F4}m/s, shaft={shaftDifference:F4}rad.");
        Laboratory.Pause();
        Laboratory.CyclesPerSecond = 1200;
        GD.Print($"PASS equivalent 70-tick run: paused for {frozenFrames} process frames after tick 68, then stepped and resumed. " +
            $"{interrupted.Cycles} CPU cycles; pose {poseDifference:F4} m, velocity {speedDifference:F4} m/s, shaft {shaftDifference:F4} rad.");
    }

    private async Task StepSimulation(bool executeCpu)
    {
        Require(arena.DebugStepSimulation(executeCpu) && arena.IsSimulationStepPending,
            "A frozen simulation should accept one pending step.");
        Require(!arena.DebugStepSimulation(executeCpu) && !arena.DebugStepInstruction(),
            "A pending tick must reject another tick or instruction request.");
        for (int frame = 0; frame < 60 && arena.IsSimulationStepPending; frame++)
        {
            await WaitFrames(1);
        }
        Require(arena.IsDebugPaused && !arena.IsSimulationStepPending, "A single tick should complete and refreeze.");
    }

    private (ushort PC, ushort SP, ulong Cycles, ulong Instructions, AvmFlags Flags, AvmStatus Status,
        ulong Registers0Through3, ulong Registers4Through7) Processor() =>
        (Cpu.PC, Cpu.SP, Cpu.Cycles, Cpu.Instructions, Cpu.Flags, Cpu.Status, RegisterWords(), RegisterWords(4));

    private (RobotTime Time, Vector3 Position, Vector3 Velocity, Vector3 AngularVelocity, Vector3 CratePosition,
        Vector3 CrateVelocity, MotorState Left, MotorState Right, SensorMeasurement? Encoder) World() =>
        (Robot.Time, RobotBody.GlobalPosition, RobotBody.LinearVelocity, RobotBody.AngularVelocity,
            Crate.GlobalPosition, Crate.LinearVelocity, arena.Motors.Left, arena.Motors.Right,
            arena.Sensors.ReadLatest("encoder.left"));

    private ulong RegisterWords(int first = 0) =>
        (ulong)Cpu.GetRegister(first) | ((ulong)Cpu.GetRegister(first + 1) << 16) |
        ((ulong)Cpu.GetRegister(first + 2) << 32) | ((ulong)Cpu.GetRegister(first + 3) << 48);

    private bool OwnsPower(float power) =>
        Math.Abs(arena.Motors.Left.Command - power) < 0.01f &&
        Math.Abs(arena.Motors.Right.Command - power) < 0.01f;

    private static bool TickElapsed(RobotTime before, RobotTime after) =>
        before.Epoch == after.Epoch && Near(after.Seconds - before.Seconds, PhysicsStep);

    private static bool Near(double left, double right) => Math.Abs(left - right) < 0.00001;

    private static byte[] DemoBytes(string name)
    {
        var demo = AvmDemos.All.Single(item => item.Name == name);
        Require(AvmDemos.TryParseHex(demo.Hex, out byte[] bytes), $"Demo {name} has malformed hex.");
        return bytes;
    }

    private void Start(byte[] image) => Require(Laboratory.Load(image) && Laboratory.Run(), "Bytecode should load and run.");

    private async Task ResetAndSettle()
    {
        arena.ResumeSimulation();
        arena.RequestReset(DriveParameters.Default);
        await WaitPhysics(20);
    }

    private async Task WaitPhysics(int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            await test.ToSignal(test.GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    private async Task WaitFrames(int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            await test.ToSignal(test.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }
}

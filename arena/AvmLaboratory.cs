using System;
using System.Collections.Generic;
using ProjectActuate.ActAsm;
using ProjectActuate.Avm;
using ProjectActuate.RobotApi;

namespace ProjectActuate;

public sealed class AvmLaboratory
{
    private readonly AvmRobotBus _bus;
    private double _credit;
    private bool _retainDebugDrive;
    private int _cyclesPerSecond = 1200;

    public AvmLaboratory(IRobot robot, Func<bool>? canActuate = null)
    {
        _bus = new AvmRobotBus(robot, canActuate);
        Cpu = new AvmCpu(bus: _bus);
    }

    public AvmCpu Cpu { get; }
    public ProgramImage? LoadedImage { get; private set; }
    public DebugMap? LoadedDebug => LoadedImage?.Debug;
    public string? LoadedProgramName { get; private set; }
    public IReadOnlyList<string> RecentCalls => _bus.RecentCalls;
    public int CyclesPerSecond
    {
        get => _cyclesPerSecond;
        set => _cyclesPerSecond = Math.Clamp(value, 60, 60000);
    }

    internal bool OwnsDrive => _bus.OwnsDrive;
    internal bool IsIssuingCommand => _bus.IsIssuingCommand;

    public bool Load(byte[] bytes)
    {
        return bytes is { Length: > 0 } && bytes.Length <= Cpu.MemorySize &&
            Load(new ProgramImage(0, bytes), "Raw bytecode");
    }

    public bool Load(ProgramImage image, string? name = null)
    {
        if (!Cpu.LoadImage(image.Memory.Span, image.Entry))
        {
            return false;
        }
        LoadedImage = image;
        LoadedProgramName = name ?? "ActASM image";
        FinishLoad("Program loaded. AVM drive released.");
        return true;
    }

    public bool Reload()
    {
        if (LoadedImage is not { } image || !Cpu.LoadImage(image.Memory.Span, image.Entry))
        {
            return false;
        }
        FinishLoad("Program reloaded. AVM drive released.");
        return true;
    }

    public bool Run()
    {
        if (!Cpu.Run())
        {
            return false;
        }
        _retainDebugDrive = false;
        return true;
    }

    public void Pause()
    {
        Cpu.Pause();
        ReleaseDrive("CPU suspended. AVM drive released.");
        _credit = 0;
    }

    public bool Step()
    {
        bool retired = Cpu.Step();
        if (Cpu.Status != AvmStatus.Running)
        {
            ReleaseDrive("Step ended. AVM drive released.");
        }
        return retired;
    }

    internal bool DebugStepInstruction()
    {
        if (Cpu.Status is not (AvmStatus.Paused or AvmStatus.Running))
        {
            return false;
        }

        bool wasRunning = Cpu.Status == AvmStatus.Running;
        Cpu.Pause();
        bool retired = Cpu.Step();
        if (wasRunning && Cpu.Status == AvmStatus.Paused)
        {
            Cpu.Run();
        }
        // While automatic execution is suspended, preserve effects of the debugger instruction.
        _retainDebugDrive = Cpu.Status != AvmStatus.Running;
        return retired;
    }

    internal void PrepareEmergencyStop()
    {
        Cpu.Pause();
        ReleaseDrive("Emergency stop. AVM drive released.", transferred: true);
        _credit = 0;
    }

    public void Reset()
    {
        ReleaseDrive("Processor reset. AVM drive released.");
        ResetProcessor();
    }

    internal void ArenaReset()
    {
        ReleaseDrive("Arena reset. AVM drive released.", transferred: true);
        ResetProcessor();
    }

    internal void LoseControl(string reason)
    {
        if (!OwnsDrive)
        {
            return;
        }
        Cpu.Pause();
        ReleaseDrive(reason, transferred: true);
        _credit = 0;
    }

    internal void Tick(double delta)
    {
        if (Cpu.Status != AvmStatus.Running)
        {
            if (!_retainDebugDrive && _bus.OwnsDrive)
            {
                ReleaseDrive("Processor is inactive. AVM drive released.");
                _credit = 0;
            }
            return;
        }
        _credit = Math.Min(4096, _credit + delta * _cyclesPerSecond);
        ulong before = Cpu.Cycles;
        Cpu.Execute((int)_credit);
        _credit -= (double)(Cpu.Cycles - before);
        if (Cpu.Status != AvmStatus.Running)
        {
            ReleaseDrive($"Processor {Cpu.Status.ToString().ToLowerInvariant()}. AVM drive released.");
            _credit = 0;
        }
    }

    private void FinishLoad(string reason)
    {
        ReleaseDrive(reason);
        _bus.ResetSamples();
        _credit = 0;
    }

    private void ReleaseDrive(string reason, bool transferred = false)
    {
        _retainDebugDrive = false;
        _bus.ReleaseDrive(reason, transferred);
    }

    private void ResetProcessor()
    {
        Cpu.Reset();
        _bus.ResetSamples();
        _credit = 0;
    }
}

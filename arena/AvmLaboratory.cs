using System;
using System.Collections.Generic;
using ProjectActuate.Avm;
using ProjectActuate.RobotApi;

namespace ProjectActuate;

public sealed class AvmLaboratory
{
    private readonly AvmRobotBus _bus;
    private double _credit;
    private int _cyclesPerSecond = 1200;

    public AvmLaboratory(IRobot robot, Func<bool>? canActuate = null)
    {
        _bus = new AvmRobotBus(robot, canActuate);
        Cpu = new AvmCpu(bus: _bus);
    }

    public AvmCpu Cpu { get; }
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
        if (!Cpu.LoadProgram(bytes))
        {
            return false;
        }
        _bus.ReleaseDrive("Program loaded. AVM drive released.");
        _bus.ResetSamples();
        _credit = 0;
        return true;
    }

    public bool Run() => Cpu.Run();

    public void Pause()
    {
        Cpu.Pause();
        _bus.ReleaseDrive("Paused. AVM drive released.");
        _credit = 0;
    }

    public bool Step()
    {
        bool retired = Cpu.Step();
        if (Cpu.Status != AvmStatus.Running)
        {
            _bus.ReleaseDrive("Step ended. AVM drive released.");
        }
        return retired;
    }

    public void Reset()
    {
        _bus.ReleaseDrive("Processor reset. AVM drive released.");
        ResetProcessor();
    }

    internal void ArenaReset()
    {
        _bus.ReleaseDrive("Arena reset. AVM drive released.", transferred: true);
        ResetProcessor();
    }

    internal void LoseControl(string reason)
    {
        if (!OwnsDrive)
        {
            return;
        }
        Cpu.Pause();
        _bus.ReleaseDrive(reason, transferred: true);
        _credit = 0;
    }

    internal void Tick(double delta)
    {
        if (Cpu.Status != AvmStatus.Running)
        {
            if (_bus.OwnsDrive)
            {
                _bus.ReleaseDrive("Processor is inactive. AVM drive released.");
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
            _bus.ReleaseDrive($"Processor {Cpu.Status.ToString().ToLowerInvariant()}. AVM drive released.");
            _credit = 0;
        }
    }

    private void ResetProcessor()
    {
        Cpu.Reset();
        _bus.ResetSamples();
        _credit = 0;
    }
}

using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using ProjectActuate.ActAsm;
using ProjectActuate.Avm;
using ProjectActuate.RobotApi;
using static ProjectActuate.ContractTests.RobotContractChecks;

namespace ProjectActuate;

public partial class ActAsmSmoke : Node
{
    private Arena _arena = null!;
    private LaboratoryPanel _panel = null!;
    private Control _cpuPanel = null!;
    private RigidBody3D _robot = null!;

    private AvmLaboratory Laboratory => _arena.Avm;
    private AvmCpu Cpu => Laboratory.Cpu;
    private Label SourceStatus => _cpuPanel.GetNode<Label>("Source/Status");
    private CodeEdit OriginalSource => _cpuPanel.GetNode<CodeEdit>("Source/Original");

    public override async void _Ready()
    {
        try
        {
            _arena = GetNode<Arena>("Arena");
            _arena.KeyboardControlEnabled = false;
            _robot = _arena.GetNode<RigidBody3D>("Robot");
            _panel = _arena.GetNode<LaboratoryPanel>("HUD/LaboratoryPanel");
            var tabs = _panel.GetNode<TabContainer>("Layout/Tabs");
            _cpuPanel = tabs.GetNode<Control>("CPU");
            tabs.CurrentTab = tabs.GetTabIdxFromControl(_cpuPanel);
            var view = _cpuPanel.GetNode<OptionButton>("View");
            view.Select(4);
            view.EmitSignal(OptionButton.SignalName.ItemSelected, 4);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            await CheckAssemblyDebugger();
            await CheckAssembledRobotPrograms();
            GD.Print("ActASM integration smoke test passed.");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PushError($"ActASM integration smoke test failed: {exception.Message}");
            GetTree().Quit(1);
        }
    }

    private async Task CheckAssemblyDebugger()
    {
        const string source = """
            .entry start
                .word 0x1234
            .org 0x20
            start:
                JMP invoke
                NOP
            invoke:
                CALL destination
                HALT
            destination:
                INC R0
                RET
            """;

        _arena.DebugPause();
        await WaitForTicks(2);
        RobotTime frozenTime = _arena.Robot.Time;
        string path = ExamplePath("debug-probe.asm");

        ProgramImage program = Assemble(path, source);
        Require(Laboratory.Load(program, "Debugger probe") && Laboratory.LoadedImage == program &&
            Laboratory.LoadedDebug == program.Debug && Laboratory.LoadedProgramName == "Debugger probe" &&
            Cpu.Status == AvmStatus.Paused && Cpu.PC == 0x20 && Cpu.ReadMemory(0) == 0x34,
            "Loading an assembled image should preserve its debug metadata, entry and initial data without running.");
        _panel.RefreshCpu();
        RequireHighlight("JMP invoke");

        Require(_arena.DebugStepInstruction() && Cpu.PC == 0x24, "JMP should take the assembled label.");
        RequireHighlight("CALL destination");
        Require(_arena.DebugStepInstruction() && Cpu.PC == 0x28 && Cpu.ReadMemory(Cpu.SP) == 0x27,
            "CALL should use the assembled address and save its sequential return PC.");
        RequireHighlight("INC R0");
        Require(_arena.DebugStepInstruction() && Cpu.GetRegister(0) == 1, "The assembled subroutine must execute real instructions.");
        RequireHighlight("RET");
        Require(_arena.DebugStepInstruction() && Cpu.PC == 0x27 && Cpu.SP == 0xfffe,
            "RET should restore the saved PC and the stack pointer.");
        RequireHighlight("HALT");

        Require(Cpu.TrySetPC(0x20) && Cpu.TryWriteMemory(0x20, 0) && Cpu.TryWriteMemory(0, 0x7f),
            "Debug owner should be able to mutate code and data.");
        _panel.RefreshCpu();
        Require(OriginalSource.GetLine(OriginalSource.GetCaretLine()).Trim() == "JMP invoke" &&
            SourceStatus.Text.Contains("live bytes changed", StringComparison.OrdinalIgnoreCase) &&
            LiveDecodeStartsWith("NOP") && program.Memory.Span[0x20] == 0x40 && program.Memory.Span[0] == 0x34,
            "Original source must be preserved while the actual decoder reports the changed bytes.");

        SetAddress(0x21);
        Require(SourceStatus.Text.Contains("original instruction operand", StringComparison.OrdinalIgnoreCase) &&
            LiveDecodeStartsWith("MUL R0, R0"),
            "A displaced PC should report the operand mapping and decode its actual arbitrary address.");
        SetAddress(0x00);
        Require(SourceStatus.Text.Contains("original data", StringComparison.OrdinalIgnoreCase),
            "A PC in data should be shown as original data.");
        SetAddress(0x10);
        Require(SourceStatus.Text.Contains("no original source", StringComparison.OrdinalIgnoreCase) &&
            LiveDecodeStartsWith("NOP"),
            "An unmapped address should continue decoding live RAM.");

        Laboratory.Reset();
        _panel.RefreshCpu();
        Require(Cpu.PC == 0x20 && Cpu.Instructions == 0 && Cpu.ReadMemory(0) == 0x7f &&
            LiveDecodeStartsWith("NOP") && Laboratory.LoadedDebug == program.Debug,
            "Reset should preserve code and initialized data changes while retaining the source map.");
        Require(Laboratory.Reload() && Cpu.PC == 0x20 && Cpu.ReadMemory(0) == 0x34 && Laboratory.LoadedImage == program,
            "Reload should restore code and initial data without losing source.");
        _panel.RefreshCpu();
        RequireHighlight("JMP invoke");
        Require(_arena.Robot.Time == frozenTime, "Debugger actions must preserve frozen robot time.");

        Require(Laboratory.Load([0x01]), "Raw bytecode should still load.");
        _panel.RefreshCpu();
        Require(Laboratory.LoadedDebug is null && SourceStatus.Text.Contains("no source map", StringComparison.OrdinalIgnoreCase) &&
            OriginalSource.Text.Length == 0 && Cpu.PC == 0 && LiveDecodeStartsWith("HALT"),
            "Raw bytecode load should remove stale source association and decode from address zero.");
        _arena.ResumeSimulation();
        GD.Print("PASS assembled placement, live CPU source highlighting, changed/operand/data/unmapped PC, reset, reload and raw loading.");
    }

    private async Task CheckAssembledRobotPrograms()
    {
        await ResetAndSettle();
        Vector3 spawn = _robot.GlobalPosition;
        StartExample("demos/sensor-approach.asm");
        await WaitForCpuStop();
        Require(Cpu.GetRegister(0) is > 0 and <= 800 && Cpu.GetRegister(7) == 0 &&
            spawn.Z - _robot.GlobalPosition.Z > 1f && DriveIsNeutral(),
            "Assembled symbolic sensor and motor addresses should drive the simulated robot until it reaches its range target.");

        await ResetAndSettle();
        spawn = _robot.GlobalPosition;
        StartExample("checked-motor-pulse.asm");
        await WaitForCpuStop();
        Require(Cpu.GetRegister(6) == 0 && Cpu.GetRegister(7) == 0 &&
            spawn.Z - _robot.GlobalPosition.Z > 0.1f && DriveIsNeutral(),
            "The assembled checked pulse should use robot time and stop both motors explicitly.");

        await ResetAndSettle();
        StartExample("demos/firmware-timed-drive.asm");
        await WaitForTicks(10);
        var active = _arena.Robot.ActiveOperation;
        Require(active is { CommandId: RobotIds.DriveFor, Status: RobotOperationStatus.Running } &&
            (ulong)active.Id == OperationIdInRegisters() && Cpu.GetRegister(7) == 0,
            "An assembled SYS should start and poll a real asynchronous firmware operation.");
        await WaitForCpuStop();
        Require(_arena.Robot.GetOperation(active!.Id) is { Status: RobotOperationStatus.Completed } &&
            Cpu.GetRegister(4) == 2 && Cpu.GetRegister(7) == 0 && DriveIsNeutral(),
            "The assembled program should observe a terminal firmware status before halting.");
        GD.Print("PASS assembled symbolic ABI programs exercised sensor approach, a checked direct motor pulse and firmware polling.");
    }

    private void RequireHighlight(string instruction)
    {
        int line = OriginalSource.GetCaretLine();
        Require(OriginalSource.GetLine(line).Trim() == instruction &&
            OriginalSource.GetLineBackgroundColor(line).A > 0.5f &&
            SourceStatus.Text.Contains("original instruction matches live", StringComparison.OrdinalIgnoreCase),
            $"Current PC {Cpu.PC:X4} should highlight '{instruction}'. {SourceStatus.Text}");
    }

    private void SetAddress(ushort address)
    {
        Require(Cpu.TrySetPC(address), $"Debugger should accept installed address {address:X4}.");
        _panel.RefreshCpu();
    }

    private bool LiveDecodeStartsWith(string text) =>
        _cpuPanel.GetNode<Label>("Decode").Text.StartsWith(text, StringComparison.Ordinal);

    private bool DriveIsNeutral() =>
        Math.Abs(_arena.Motors.Left.Command) < 0.001f && Math.Abs(_arena.Motors.Right.Command) < 0.001f;

    private ulong OperationIdInRegisters() => Cpu.GetRegister(0) | ((ulong)Cpu.GetRegister(1) << 16) |
        ((ulong)Cpu.GetRegister(2) << 32) | ((ulong)Cpu.GetRegister(3) << 48);

    private static string ExamplePath(string name) =>
        ProjectSettings.GlobalizePath("res://examples/actasm/" + name);

    private static ProgramImage Assemble(string path, string source)
    {
        var result = Assembler.Assemble(path, source, include => File.Exists(include) ? File.ReadAllText(include) : null);
        return result.Image ?? throw new InvalidOperationException(string.Join(System.Environment.NewLine, result.Diagnostics));
    }

    private void StartExample(string filename)
    {
        string path = ExamplePath(filename);
        ProgramImage program = Assemble(path, File.ReadAllText(path));
        Require(Laboratory.Load(program, filename) && Laboratory.Run(), $"{filename} should load and run.");
    }

    private async Task ResetAndSettle()
    {
        _arena.RequestReset(DriveParameters.Default);
        await WaitForTicks(20);
    }

    private async Task WaitForCpuStop()
    {
        for (int tick = 0; tick < 420 && Cpu.Status == AvmStatus.Running; tick++)
        {
            await WaitForTicks(1);
        }
        Require(Cpu.Status == AvmStatus.Halted,
            $"Assembled program did not halt normally. CPU {Cpu.Status}, PC {Cpu.PC:X4}. {Cpu.Fault?.Message}");
    }

    private async Task WaitForTicks(int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }
}

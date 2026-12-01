using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ProjectActuate.Avm;
using static ProjectActuate.AvmTests.Checks;

namespace ProjectActuate.AvmTests;

internal static class GoldenVectors
{
    internal static int Run()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "golden-v1.json");
        var data = JsonSerializer.Deserialize<GoldenFile>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Require(data is { SchemaVersion: 1 } && data.Vectors.Count > 0, "Invalid AVM golden-vector schema.");
        foreach (var vector in data!.Vectors)
        {
            Run(vector);
        }

        return data.Vectors.Count;
    }

    private static void Run(Vector vector)
    {
        var bus = vector.Bus switch
        {
            "recording" => new TestBus(false),
            "throwing" => new TestBus(true),
            null => null,
            _ => throw new InvalidOperationException($"Unknown bus fixture in {vector.Name}."),
        };
        var cpu = new AvmCpu(vector.MemorySize ?? 256, bus);
        Require(cpu.LoadProgram(Convert.FromHexString(vector.ProgramHex.Replace(" ", "")), vector.Entry ?? 0),
            $"{vector.Name}: load rejected.");
        foreach (var (register, value) in vector.InitialRegisters ?? [])
        {
            Require(cpu.TrySetRegister(register, value), $"{vector.Name}: failed to seed R{register}.");
        }
        foreach (var (address, value) in vector.InitialMemory ?? [])
        {
            Require(cpu.TryWriteMemory(address, value), $"{vector.Name}: failed to seed RAM[{address}].");
        }
        if (vector.InitialSp is ushort sp)
        {
            Require(cpu.TrySetSP(sp), $"{vector.Name}: failed to seed SP.");
        }

        for (int step = 0; step < (vector.Steps ?? 512) && cpu.Status == AvmStatus.Paused; step++)
        {
            cpu.Step();
        }

        var expected = vector.Expected;
        Check("status", expected.Status, cpu.Status.ToString());
        Check("PC", expected.Pc, cpu.PC);
        Check("SP", expected.Sp ?? (ushort)(cpu.MemorySize - 2), cpu.SP);
        Check("cycles", expected.Cycles, cpu.Cycles);
        Check("instructions", expected.Instructions, cpu.Instructions);
        Check("flags", expected.Flags, (int)cpu.Flags);
        Check("fault", expected.Fault, cpu.Fault?.Code.ToString());
        if (cpu.Fault is { } fault)
        {
            Check("fault PC", expected.Pc, fault.PC);
        }
        foreach (var (register, value) in expected.Registers)
        {
            Check($"R{register}", value, cpu.GetRegister(register));
        }
        foreach (var (address, value) in expected.Memory ?? [])
        {
            Check($"RAM[{address}]", value, cpu.ReadMemory(address));
        }
        foreach (var (address, text) in expected.Decoded ?? [])
        {
            Check($"decode[{address}]", text, cpu.Decode(address).Text);
        }
        Require((bus?.Calls ?? []).SequenceEqual(expected.Calls ?? []), $"{vector.Name}: bus trace mismatch.");

        void Check<T>(string field, T wanted, T actual) =>
            Require(EqualityComparer<T>.Default.Equals(wanted, actual),
                $"{vector.Name}: {field} expected {wanted}, got {actual}.");
    }

    private sealed record GoldenFile(int SchemaVersion, List<Vector> Vectors);

    private sealed record Vector(
        string Name, string ProgramHex, Expected Expected, int? MemorySize = null, ushort? Entry = null,
        int? Steps = null, ushort? InitialSp = null, Dictionary<int, ushort>? InitialRegisters = null,
        Dictionary<int, byte>? InitialMemory = null, string? Bus = null);

    private sealed record Expected(
        string Status, ushort Pc, ulong Instructions, ulong Cycles, int Flags, Dictionary<int, ushort> Registers,
        ushort? Sp = null, string? Fault = null, Dictionary<int, byte>? Memory = null,
        Dictionary<ushort, string>? Decoded = null, List<BusCall>? Calls = null);

    private sealed record BusCall(
        string Kind, ushort? Component = null, ushort? Property = null, ushort? Value = null, ushort? Service = null);

    private sealed class TestBus(bool throws) : IAvmBus
    {
        internal List<BusCall> Calls { get; } = [];

        public ushort Read(ushort component, ushort property, out ushort status)
        {
            Calls.Add(new("read", component, property));
            ThrowIfRequested();
            status = 3;
            return 0x4567;
        }

        public ushort Write(ushort component, ushort property, ushort value)
        {
            Calls.Add(new("write", component, property, value));
            ThrowIfRequested();
            return 4;
        }

        public void SystemCall(ushort service, Span<ushort> registers)
        {
            Calls.Add(new("sys", Service: service));
            registers[0] = service;
            registers[6] = 0x6543;
            registers[7] = 0x55;
            ThrowIfRequested();
        }

        private void ThrowIfRequested()
        {
            if (throws)
            {
                throw new InvalidOperationException("Test host fault.");
            }
        }
    }
}

internal static class Checks
{
    internal static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

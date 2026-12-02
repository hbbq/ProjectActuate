using System.Numerics;
using ProjectActuate.ActScript;
using ProjectActuate.Avm;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed record IntegerFormat(int Bits, bool Signed)
    {
        public string Name => (Signed ? "int" : "uint") + Bits;
        public BigInteger Min => Signed ? -(BigInteger.One << (Bits - 1)) : 0;
        public BigInteger Max => (BigInteger.One << (Signed ? Bits - 1 : Bits)) - 1;
        // Each occupied word in this pattern differs, including after sign extension.
        public BigInteger Sample => Signed ? Min + (0x123456789ab & Max) : Max - (0x123456789ab & Max);
    }

    private static readonly IntegerFormat[] Formats =
        (from w in new[] { 8, 16, 32, 64 } from s in new[] { true, false } select new IntegerFormat(w, s)).ToArray();

    private static void Value(CompiledProgram build, AvmCpu cpu, string name, string type, BigInteger expected)
    {
        var slot = build.Map.Globals.Single(s => s.Name == name);
        int bytes = type == "bool" ? 1 : Formats.Single(f => f.Name == type).Bits / 8;
        Require(slot.Type == type && slot.Width == bytes && slot.Address % Math.Min(bytes, 2) == 0 &&
            slot.Address + bytes <= build.Map.Entry, $"{name}: incorrect typed map entry.");
        for (int i = 0; i < bytes; ++i)
        {
            byte wanted = (byte)((expected >> (8 * i)) & 255);
            byte actual = cpu.ReadMemory(slot.Address + i);
            Require(actual == wanted, $"{name} ({type}): expected {expected}, byte {i} was {actual:X2}, expected {wanted:X2}.");
        }
    }

    private static bool SetInput(CompiledProgram build, AvmCpu cpu, string name, BigInteger value)
    {
        var slot = build.Map.Globals.Single(s => s.Name == name);
        for (int i = 0; i < slot.Width; ++i)
            if (!cpu.TryWriteMemory(slot.Address + i, (byte)((value >> (8 * i)) & 255))) return false;
        return true;
    }

}

using System.Numerics;
using ProjectActuate.ActScript;

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class FlowChecks
    {
        private void Iterations()
        {
            const string d1 = G + "var n: int16 = 4; main { repeat n as i { r = r * 10 + i; n = 0 } }";
            var count = RunCase("D1", d1, "r=123 n=0", inferred: "i=int16");
            Require(GlobalReads(count).Count(n => n == "n") == 1, "D1 count capture");
            foreach (int n in new[] { 0, -2 }) RunCase("D1", d1, $"r=0 n={n}", $"n={n}");
            RunCase("D1-no-index", d1.Replace(" as i", "").Replace("r = r * 10 + i; n = 0", "r++"), "r=4");
            Bad("D2-const", G + "const n = 1 - 2; main { repeat n {} }", "ACT-CONST-RANGE", "n");
            Bad("D2-negative", "main { repeat -1 {} }", "ACT-CONST-RANGE", "-1");
            Bad("D2-computed", "main { repeat (1 - 2) {} }", "ACT-CONST-RANGE", "1 - 2");
            RunCase("D2-wide", G + "main { repeat uint64(4294967296) as i { r = int16(i); break } }", "r=0", inferred: "i=uint64");
            var borrow = RunCase("D2-borrow", G+"main { repeat uint64(4294967297) as i { r++; break if i == 1 } }","r=2");
            var remaining = borrow.Map.Locals.Single(l=>l.Name.StartsWith("$ remaining"));
            Require(remaining.Width==8 && Enumerable.Range(0,8).All(i=>_lastCpu!.ReadMemory(remaining.Address+i)==(i<4 ? 255 : 0)),
                "D2 countdown did not propagate borrow across the low 32 bits");
            foreach (var (stmt, token) in new[] { ("repeat 2 as i { i++ }", "i"), ("for j in 1..2 { j = 0 }", "j"), ("for j in 1..2 { j += 1 }", "j") })
                Bad("D3-readonly", G + "main { " + stmt + " }", "ACT-IMMUTABLE", token);
            Bad("D3-scope", G + "main { repeat 2 as i {}; r = i }", "ACT-NAME", "i");
            Bad("D3-shadow", G + "main { for R in 1..3 {} }", "ACT-SHADOW", "R");
            foreach (string stmt in new[] { "repeat true {}", "for i in true..true {}", "for i in 1..2 step true {}" })
                Bad("D3-type", "main { " + stmt + " }", "ACT-TYPE", "true");
            const string d4 = G + "var lo: int16 = 2; var hi: int16 = 7; var s: int16 = 2; ";
            var captures = RunCase("D4", d4 + "main { for i in lo..hi step s { r = r * 10 + i; lo = 9; hi = 0; s = -1 } }", "r=246 lo=9 hi=0 s=-1");
            Require(GlobalReads(captures).Where(n => n != "r").SequenceEqual(["lo", "hi", "s"]), "D4 capture order");
            RunCase("D4-default", d4 + "main { for i in lo..hi { r++ } }", "r=6");
            foreach (var (lo, hi, s, r) in new[] { (5, 2, 1, 0), (2, 5, -1, 0), (4, 4, -3, 4), (5, 1, -3, 52) })
                RunCase("D5", d4 + "main { for i in lo..hi step s { r = r * 10 + i } }", $"r={r}", $"lo={lo} hi={hi} s={s}");
            void Range(string id, string type, BigInteger lo, BigInteger hi, string stepType, BigInteger step, int count, BigInteger last)
            {
                string src = G + $"var lo: {type} = {lo}; var hi: {type} = {hi}; var s: {stepType} = {step}; " +
                    $"var last: {type} = 0; main {{ for i in lo..hi step s {{ last = i; r++ }} }}";
                var run = RunCase(id, src, $"last={last} r={count}", inferred: "i=" + type);
                int body = run.Map.ControlTargets.Single(t => t.FlowRole == "loop-body").Address;
                Require(_visits.GetValueOrDefault(body) == count, id + " endpoint entries");
            }
            foreach (int bits in new[] { 8, 16, 32, 64 })
            {
                BigInteger top = BigInteger.One << bits;
                Range("D6", "int" + bits, top / 2 - 2, top / 2 - 1, "int16", 1, 2, top / 2 - 1);
                Range("D6", "int" + bits, 1 - top / 2, -top / 2, "int16", -1, 2, -top / 2);
                Range("D6", "uint" + bits, top - 2, top - 1, "int16", 1, 2, top - 1);
                Range("D6", "uint" + bits, 1, 0, "int16", -1, 2, 0);
            }
            Range("D7", "uint64", ulong.MaxValue - 1, ulong.MaxValue, "int16", 2, 1, ulong.MaxValue - 1);
            Range("D7", "int64", long.MaxValue, long.MinValue, "int64", long.MinValue, 2, -1);
            Range("D7", "uint64", 1, 0, "int64", long.MinValue, 1, 1);
            Range("D7", "uint8", 0, 255, "uint64", 4294967296, 1, 0);
            const string proofSource = G + "main { for i in uint64(0)..uint64(18446744073709551615) { r++ } }";
            var full = Build(target, "D7-proof", proofSource);
            _listings.TryAdd(full.Assembly,full.Avmi);
            Require(full.Report.IterationBounds?.Single().Iterations == "18446744073709551616" &&
                BigInteger.Parse(full.Report.CountedPathBound!.Instructions) > ulong.MaxValue, "D7 full domain proof");
            Record(new
            {
                id = "D7-proof",
                source = proofSource,
                expected = "18446744073709551616",
                full.Report.IterationBounds,
                full.Report.CountedPathBound,
                full.Report.CodeBytes,
                full.Report.InitialImageBytes,
                full.Report.FileBytes
            });
            RunCase("D7-mixed", G + "main { for i in int16(-1)..uint16(1) { r++ } }", "r=3", inferred: "i=int32");
            Bad("D7-incompatible", G + "main { for i in int64(1)..uint64(2) {} }", "ACT-TYPE", "for");
            const string d8 = G + "var s: int16 = 0; main { r = 5; for i in 9..1 step s { r = 6 }; r = 7 }";
            var invalid = RunCase("D8", d8, "r=5", terminal: "invalidrangestep");
            var terminal = invalid.Map.Ranges.Single(range => range.TerminalReason == "InvalidRangeStep");
            Require(d8.Substring(terminal.Source!.Start, terminal.Source.Length) == "s" && _visits.ContainsKey(terminal.Address), "D8 mapped zero");
            Bad("D8-constant", d8.Replace("step s", "step (2 - 2)"), "ACT-CONST-RANGE", "2 - 2");
            var wideZero = d8.Replace("s: int16", "s: uint64");
            RunCase("D8-wide-zero", wideZero, "r=5", terminal: "invalidrangestep");
            RunCase("D8-high-limb", wideZero, "r=7", "s=4294967296");
            RunCase("D8-direction", d8, "r=7", "s=2");
            const string d9 = G + "var a: int16 = 1; var b: int16 = 1; var c: int16 = 1; main { for i in (1 / a)..(2 / b) step (3 / c) { r++ } }";
            foreach (var (name, pos) in new[] { ("a", 0), ("b", 1), ("c", 2) })
            {
                var fault = RunCase("D9", d9, "r=0", name + "=0", "fault /");
                var slashes = fault.Map.Ranges.Where(m => m.Source?.Start == d9.IndexOf("/ " + name)).ToArray();
                Require(slashes.Any(m => _visits.ContainsKey(m.Address)), "D9 fault order " + pos);
                foreach (string later in new[] { "a", "b", "c" }.Skip(pos + 1))
                    Require(!fault.Map.Ranges.Any(m => m.Source?.Start == d9.IndexOf("/ " + later) && _visits.ContainsKey(m.Address)), "D9 evaluated later operand");
            }
            RunCase("D9", d9, "r=1");
            const string d10 = G + "main { outer: for j in 1..3 { repeat 2 as i { continue outer if i == 1; r += j } } }";
            var nested = RunCase("D10", d10, "r=6");
            Require(nested.Report.CountedPathBound != null && nested.Report.IterationBounds?.Count == 2, "D10 nested proof");
            RunCase("D10-break", d10.Replace("continue outer", "break outer"), "r=1");
            RunCase("D10-last", G + "main { repeat 2 as i { r++; continue if i == 1 } }", "r=2");
        }
    }
}

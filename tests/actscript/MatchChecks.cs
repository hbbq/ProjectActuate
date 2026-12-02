namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class FlowChecks
    {
        private void Matches()
        {
            const string pre = G + "var b: uint8 = 0; var den: int16 = 0; ";
            const string stmt = "match b { case 0, 3..5 { r = 1; b = 8 } case 8 { r = 2 } }";
            foreach (var (b, r) in new[] { (0, 1), (4, 1), (8, 2), (7, 0) })
            {
                var build = RunCase("E1", pre + "main { " + stmt + " }", $"r={r}", $"b={b}");
                Require(GlobalReads(build).Count(n => n == "b") == 1, "E1 once-only subject");
            }
            Bad("E1-partial", pre + "main { var x: int16; " + stmt.Replace("r =", "x =") + "; r = x }", "ACT-UNASSIGNED", "x");
            const string v = "match b { case 0..254 { uint8(4) } case 255 { 5 } }";
            foreach (int b in new[] { 254, 255 })
                RunCase("E2", pre + "main { let v = " + v + "; r = v }", b == 254 ? "r=4" : "r=5", $"b={b}", inferred: "v=uint8");
            Bad("E2-gap", pre + "main { r = " + v.Replace("254", "253") + " }", "ACT-MATCH-COVERAGE", "b");
            const string boolean = "match g { case true { 9 } case false { 4 } default { 1 / den } }";
            RunCase("E2-bool", pre + "main { r = " + boolean + " }", "r=4");
            RunCase("E2-bool", pre + "main { r = " + boolean + " }", "r=9", "g=1");
            foreach (var (pattern, code, token) in new[]{
                ("case 1..4 {} case 4,9 {}","ACT-MATCH-OVERLAP","4"),
                ("case 7,7 {}","ACT-MATCH-OVERLAP","7"),("case uint8(256),0 {}","ACT-MATCH-OVERLAP","0"),
                ("case 4..1 {}","ACT-MATCH-INTERVAL","4..1"),("case 256 {}","ACT-CONST-RANGE","256"),
                ("case true {}","ACT-TYPE","true"),("case den {}","ACT-NONCONST-INIT","den"),
                ("default {} default {}","ACT-MATCH-DEFAULT","default"),("default {} case 1 {}","ACT-MATCH-DEFAULT","case")})
                Bad("E3", pre + "main { match b { " + pattern + " } }", code, token);
            const string e4 = "main { r = match den { case 0 { 4 } default { 12 / den } } }";
            RunCase("E4", pre + e4, "r=4");
            RunCase("E4", pre + e4, "r=4", "den=3");
            RunCase("E4-fault", pre + e4.Replace("12 / den", "12 / 0"), "r=99", "r=99 den=3", "fault /");
            foreach (var (arm, code, token) in new[] { ("missing", "ACT-NAME", "missing"), ("den", "ACT-NONCONST-INIT", "den") })
                Bad("E4-required", pre + "const k = match true { case true { 4 } default { " + arm + " } }; main {} ", code, token);
            RunCase("E4-required", pre + "const k = match true { case true { 4 } default { 1 / 0 } }; main { r=k }", "r=4");
            Bad("E4-required-fault", pre + "const k = match false { case true { 4 } default { 1 / 0 } }; main {}", "ACT-CONST-DIVZERO", "/");
            const string max = "var u: uint64 = 18446744073709551615; ";
            const string upper = "match u { case 0..18446744073709551614 { 1 } case 18446744073709551615 { 2 } }";
            RunCase("E5", pre + max + "main { r=" + upper + " }", "r=1", "u=18446744073709551614");
            RunCase("E5", pre + max + "main { r=" + upper + " }", "r=2");
            Bad("E5-gap", pre + max + "main { r=" + upper.Replace("case 18446744073709551615 { 2 }", "") + " }", "ACT-MATCH-COVERAGE", "u");
            RunCase("E-wide-outer", pre + max + "main { u=uint64(4294967296)+uint64(" + upper + ") }", "u=4294967298");
            foreach (string type in new[] { "int8", "uint8", "int16", "uint16", "int32", "uint32", "int64", "uint64" })
                RunCase("E-domain", G + $"var s:{type}=2; main {{ r=match s {{ case 1..3 {{ 8 }} default {{ 0 }} }} }}", "r=8");
            Bad("E-dead-type", pre + "main { match g { case true {} case false {} default { r=true } } }", "ACT-TYPE", "true");
            RunCase("E-short", pre + "main { if false and match g { default { 1 / den == 0 } } { r=7 } }", "r=0");
            RunCase("E-short-active", pre + "main { if true and match g { default { 1 / den == 0 } } { r=7 } }", "r=7", "den=2");
            RunCase("E-short-fault", pre + "main { if true and match g { default { 1 / den == 0 } } { r=7 } }", "r=0", terminal:"fault /");
            RunCase("E-exhaustive-DA", pre + "main { var x:int16; match g { case true { x=7 } case false { x=8 } default { r=x } }; r=x }", "r=8");
        }
    }
}

namespace ProjectActuate.ActScriptChecks;

internal static partial class Program
{
    private sealed partial class FlowChecks
    {
        private void Labels()
        {
            const string f1 = G + "main { again:; r++; goto AGAIN if r < 3; goto done; r = 77; done:; r += 2 }";
            var cyclic = RunCase("F1", f1, "r=5");
            Require(cyclic.Report.UnavailableBound != null, "F1 unproved cycle");
            RunCase("F1-newline", f1.Replace("again:;", "again:\n"), "r=5");
            const string f2 = G + "main { var x:int16; goto use if g; x=2; halt if h; use:; r=x }";
            Bad("F2", f2, "ACT-UNASSIGNED", "x");
            string assigned = f2.Replace("var x:int16", "var x:int16=1");
            RunCase("F2", assigned, "r=1", "g=1");
            RunCase("F2", assigned, "r=0", "h=1", "halt");
            RunCase("F2", assigned, "r=2");
            foreach (var (stmt, code, name) in new[]{
                ("goto a; { a: }","ACT-GOTO-SCOPE","a"),("{ goto a }; { a: }","ACT-GOTO-SCOPE","a"),
                ("goto a; loop { a:; break }","ACT-GOTO-SCOPE","a"),
                ("a: loop { goto a }","ACT-GOTO-TARGET","a"),("goto gone","ACT-GOTO-TARGET","gone"),
                ("goto 12","ACT-SYNTAX","12"),("a:; A:","ACT-SHADOW","A"),
                ("r:","ACT-SHADOW","r"),("a:; { let A=1 }","ACT-SHADOW","A"),
                ("a:; A: while g {}","ACT-SHADOW","A"),("halt; goto unknown","ACT-GOTO-TARGET","unknown")})
                Bad("F3", G + "main { " + stmt + " }", code, name);
            foreach (string declaration in new[] { "let k=1", "const k=1", "var k:int16" })
            {
                Bad("F3-forward", G + "main { goto a; " + declaration + "; a: }", "ACT-GOTO-BARRIER", "a");
                Bad("F3-back", G + "main { a:; " + declaration + "; goto a }", "ACT-GOTO-BARRIER", "a");
            }
            RunCase("F3-exit", G + "main { { let k=1; r=k; goto done }; r=77; done:; r++ }", "r=2");
            RunCase("F4", G + "main { goto live; halt; live:; r=9 }", "r=9");
            var dead = RunCase("F4-dead", G + "main { halt; dead:; goto dead }", "r=0", terminal: "halt");
            Require(dead.Report.UnavailableBound == null && dead.Report.ForwardPathBound?.Instructions == 1, "dead cycle affected proof");
            const string f5 = G + "main { goto second if g; first:; r++; goto end if r>=3; second:; r++; goto first; end:; halt }";
            RunCase("F5", f5, "r=3", terminal: "halt");
            RunCase("F5", f5, "r=4", "g=1", "halt");
            const string mixed = G + "var w:uint32=0; main { for j in 1..4 { repeat 2 as i { " +
                "w+=match i { case 0 { uint32(j)*2 } default { uint32(if g { j } else { 1 }) } }; " +
                "goto done if w>=10 } }; done:; r=int16(w) }";
            RunCase("F-combined", mixed, "r=14 w=14");
            Bad("F-dead-inference", G + "main { halt; dead:; var x=x }", "ACT-TYPE", "x");
            Bad("F-live-inference", G + "main { goto live; halt; live:; var x=x }", "ACT-UNASSIGNED", "x");
            Bad("C-dead-inference", G + "main { loop {}; var x=x }", "ACT-TYPE", "x");
            Bad("F-reentry", G + "main { mark:; { var x:int16; goto mark if g; r=x } }", "ACT-UNASSIGNED", "x");
        }
    }
}

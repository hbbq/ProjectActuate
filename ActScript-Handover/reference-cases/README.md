# Candidate reference cases — not run
These are proposed fixtures, not a formal grammar or executed test suite. Each must become a complete isolated test with explicit observation target. Resolve open numeric/typing/ABI details before declaring normative.

| ID | Decisions | Case | Expected |
|---|---|---|---|
| RC-001 | 1.1,1.3,5.1 | main with local arithmetic and global result | HALT; result 30 |
| RC-002 | 1.1 | two main blocks | diagnostic |
| RC-003 | 1.4,5.4 | mutate global, reset then reload | reset preserves; reload restores |
| RC-004 | 3.3 | var x: uint8 = 256 | diagnostic |
| RC-005 | 6.1,14.3 | mutable uint16 65535 then += 1 | runtime 0, even when optimized |
| RC-006 | 6.3,6.6 | false and effectful boolean call | no call |
| RC-007 | 4.1–4.4 | 2m + 30cm | 2300 mm |
| RC-008 | 4.3 | distance = 50% | dimension mismatch |
| RC-009 | 7.3 | repeat 4 as i | indices 0..3, count evaluated once |
| RC-010 | 8.2 | out value not assigned on normal return | diagnostic |
| RC-011 | 9.7,14.4 | discard sensor value | actual read and failure handling preserved |
| RC-012 | 10.5 | missing required gyro | diagnostic; optional const branch may compile |
| RC-013 | 11.3 | NoReturn vs valid zero | distinguish statuses |
| RC-014 | 12.3 | conflicting exclusive resource starts | Busy, no implicit replacement |
| RC-015 | 13.1 | map[x,y] in width 12 | offset x+12*y times element size |
| RC-016 | 13.5 | word 0x1234 stored in RAM | bytes 34 12 |
| RC-017 | 13.6 | pointer to address zero | not automatically null |
| RC-018 | 14.6 | live value across SYS | preserved or recomputed legally |
| RC-019 | 15.2 | breakpoint before instruction | original program bytes unchanged |
| RC-020 | 15.9 | deploy upload only | no automatic movement |

Example first vertical slice (provisional syntax):
```text
var result: int16 = 0
main {
    var a = 10
    var b = 20
    result = a + b
}
```
Observe global result via symbol address after actual AVM HALT. Also test negative syntax and unsupported features. Do not optimize the test oracle away: ensure externally observable test storage is retained.

Example eventual robot program:
```text
main {
    repeat 4 {
        Drive.Forward(2m)
        Drive.TurnRight(90deg)
    }
}
```
Method signatures illustrative; blocking wrappers must actually poll and handle status, not pretend SYS completes movement. Geometry is not a physical guarantee.

# AVM-16 hand-authored bytecode

Select a demonstration under **CPU → Program** or paste its hex bytes and select **Load hex**. The loader places the bytes at 0000. The listings explain the bytes and use labels for readability. The decoder always reads current RAM.

The corresponding ActASM source files assemble to these same bytes and entry points. Load them in ActASM to edit or inspect the original source while stepping the resulting machine code. [ActASM demonstrations](../examples/actasm/demos) · [Language reference](ACTASM.md)

## Arithmetic

R0 ends at 60 after addition and multiplication.

```text
11 00 07 00 11 01 05 00 20 00 01 24 00 01 01
```

```text
MOVI R0,7
MOVI R1,5
ADD R0,R1
MUL R0,R1
HALT
```

## Counting loop

R0 increments to five and exits via CMP and JNZ.

```text
11 00 00 00 11 01 05 00 27 00 37 00 01 42 08 00
 01
```

```text
MOVI R0,0
MOVI R1,5
again: INC R0
CMP R0,R1
JNZ again
HALT
```

## Conditional branch

Signed less-than takes the branch and sets R2 to one.

```text
11 00 03 00 11 01 08 00 37 00 01 4B 13 00 11 02
 00 00 01 11 02 01 00 01
```

```text
MOVI R0,3
MOVI R1,8
CMP R0,R1
JL less
MOVI R2,0
HALT
less: MOVI R2,1
HALT
```

## Memory round trip

Write and load BEEF, then read the high byte by pointer.

```text
11 00 EF BE 19 00 00 01 17 01 00 01 11 02 01 01
 12 03 02 01
```

```text
MOVI R0,BEEFh
STWA R0,0100h
LDWA R1,0100h
MOVI R2,0101h
LDB R3,R2
HALT
```

## Stack and subroutine

Preserve seven on the stack, call an increment routine and return.

```text
11 00 07 00 50 00 52 0C 00 51 01 01 27 00 53
```

```text
MOVI R0,7
PUSH R0
CALL sub
POP R1
HALT
sub: INC R0
RET
```

## Read front range

Read port 0030 property zero. R0 is millimetres and R7 is the result code.

```text
11 01 30 00 11 02 00 00 70 00 01 02 01
```

```text
MOVI R1,0030h
MOVI R2,0
IN R0,R1,R2
HALT
```

## Motor pulse

Run both motors at 45% power for about 500 robot milliseconds.

```text
11 00 01 00 11 01 00 00 11 02 C2 01 71 00 01 02
 38 07 07 42 3A 00 11 00 02 00 71 00 01 02 38
 07 07 42 3A 00 72 00 00 10 04 00 11 05 F4 01
 72 00 00 22 00 04 37 00 05 49 2E 00 01
```

```text
MOVI R0,1
MOVI R1,0
MOVI R2,450
OUT R0,R1,R2
TEST R7,R7
JNZ stop
MOVI R0,2
OUT R0,R1,R2
TEST R7,R7
JNZ stop
SYS 0000h
MOV R4,R0
MOVI R5,500
wait: SYS 0000h
SUB R0,R4
CMP R0,R5
JBE wait
stop: HALT
```

## Sensor approach

From spawn, drive toward the crate until the front sensor reaches 800 mm. An unusable reading ends the run.

```text
11 01 30 00 11 02 00 00 11 03 20 03 70 00 01 02
 38 07 07 42 4F 00 37 00 03 49 4F 00 11 04 01
 00 11 05 02 00 11 06 26 02 71 04 02 06 38 07
 07 42 4F 00 71 05 02 06 38 07 07 42 4F 00 70
 00 01 02 38 07 07 42 4F 00 37 00 03 49 4F 00
 40 3C 00 01
```

```text
MOVI R1,0030h
MOVI R2,0
MOVI R3,800
IN R0,R1,R2
TEST R7,R7
JNZ stop
CMP R0,R3
JBE stop
MOVI R4,1
MOVI R5,2
MOVI R6,550
OUT R4,R2,R6
TEST R7,R7
JNZ stop
OUT R5,R2,R6
TEST R7,R7
JNZ stop
check: IN R0,R1,R2
TEST R7,R7
JNZ stop
CMP R0,R3
JBE stop
JMP check
stop: HALT
```

## Firmware timed drive

Submit DriveFor at 45% for one second, then poll its operation ID and halt.

```text
11 00 E8 03 11 01 C2 01 72 10 00 38 07 07 42 24
 00 72 18 00 38 07 07 42 24 00 11 06 01 00 37
 04 06 41 11 00 01
```

```text
MOVI R0,1000
MOVI R1,450
SYS 0010h
TEST R7,R7
JNZ stop
poll: SYS 0018h
TEST R7,R7
JNZ stop
MOVI R6,1
CMP R4,R6
JZ poll
stop: HALT
```

## Stack frame

Freeze and step through the program. R6 receives the original SP. R5 holds the address of a local word and R3 receives 1234h from it. SETSP restores the empty-stack sentinel before HALT. The local word remains in RAM until overwritten.

```text
1A 06 10 05 06 11 01 02 00 22 05 01 1B 05 11
 02 34 12 15 05 02 13 03 05 1B 06 01
```

```text
GETSP R6
MOV R5,R6
MOVI R1,2
SUB R5,R1
SETSP R5
MOVI R2,1234h
STW R5,R2
LDW R3,R5
SETSP R6
HALT
```

## Indirect subroutine

Step CALLR at 0004 and inspect the saved return word 0006h at SP. PC becomes 0007h. RET restores SP and returns to HALT with R0 equal to 1.

```text
11 03 07 00 54 03 01 27 00 53
```

```text
MOVI R3,0007h
CALLR R3
HALT
INC R0
RET
```

## Debug motor hold

Reset the arena, freeze, load the demo and select **Step instruction** six times. Both motors receive 450 per mille and AVM keeps drive ownership. The chassis and robot time stay still as you step. Clear **Run CPU on tick** and select **Tick** several times to observe movement and sensor updates with the PC and counters fixed. **Emergency stop** zeros both outputs while preserving the freeze.

```text
11 00 01 00 11 01 00 00 11 02 C2 01 71 00 01 02
 11 00 02 00 71 00 01 02 40 18 00
```

```text
MOVI R0,1
MOVI R1,0
MOVI R2,450
OUT R0,R1,R2
MOVI R0,2
OUT R0,R1,R2
hold: JMP hold
```

## Debug firmware hold

From a reset arena, freeze, load the demo and step three instructions to submit a one-second DriveFor. Inspect the active operation and recorded SYS call. While frozen, the operation retains its ID and elapsed time. Tick once with **Run CPU on tick** cleared and watch elapsed robot time advance by one physics timestep. **Resume** lets the same operation run to completion. Repeat and use **Suspend CPU** while it is active to see explicit cancellation.

```text
11 00 E8 03 11 01 C2 01 72 10 00 40 0B 00
```

```text
MOVI R0,1000
MOVI R1,450
SYS 0010h
hold: JMP hold
```

## Reset and reload

Load and run this program, or freeze and step through the store. It replaces the first opcode with HALT. **Reset CPU** returns to 0000 and the live decode shows HALT. **Reload program** returns to the same entry and restores MOVI and the initial RAM image.

```text
11 00 01 00 18 00 00 00 01
```

```text
MOVI R0,1
STBA R0,0000h
HALT
```

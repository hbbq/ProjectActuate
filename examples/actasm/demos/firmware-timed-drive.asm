; Start a one-second firmware drive at 45% power.
; Poll with the operation ID still in R0-R3. Read terminal state in R4 or any ABI error in R7.
.include "../robot-abi-1.0.inc"
.equ DURATION_MS, 1000
.equ POWER, 450
.entry start
start:
    MOVI R0, DURATION_MS
    MOVI R1, POWER
    SYS SYS_DRIVE_FOR
    TEST R7, R7
    JNZ stop
poll:
    SYS SYS_POLL
    TEST R7, R7
    JNZ stop
    MOVI R6, OP_RUNNING
    CMP R4, R6
    JZ poll
stop:
    HALT

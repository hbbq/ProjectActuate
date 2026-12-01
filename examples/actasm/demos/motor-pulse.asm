; Reference 500 ms pulse. The robot host releases AVM drive on this normal HALT.
; This fixture checks both motor writes. See checked-motor-pulse.asm for explicit clock checks and stop.
.include "../robot-abi-1.0.inc"
.equ POWER, 450
.equ DURATION_MS, 500
.entry start
start:
    MOVI R0, PORT_MOTOR_LEFT
    MOVI R1, PROP_MOTOR_POWER
    MOVI R2, POWER
    OUT R0, R1, R2
    TEST R7, R7
    JNZ stop
    MOVI R0, PORT_MOTOR_RIGHT
    OUT R0, R1, R2
    TEST R7, R7
    JNZ stop
    SYS SYS_ROBOT_TIME
    MOV R4, R0
    MOVI R5, DURATION_MS
wait:
    SYS SYS_ROBOT_TIME
    SUB R0, R4
    CMP R0, R5
    JBE wait
stop:
    HALT

; Drive for half a second using direct motor writes and robot time.
; Inspect R6 for the first failed call status and R7 for the final STOP status.
.include "robot-abi-1.0.inc"
.equ DURATION_MS, 500
.equ POWER, 450
.entry start

start:
    SYS SYS_ROBOT_TIME
    TEST R7, R7
    JNZ finish
    MOV R4, R0
    MOVI R5, PROP_MOTOR_POWER
    MOVI R6, POWER
    MOVI R0, PORT_MOTOR_LEFT
    OUT R0, R5, R6
    TEST R7, R7
    JNZ finish
    MOVI R0, PORT_MOTOR_RIGHT
    OUT R0, R5, R6
    TEST R7, R7
    JNZ finish
    MOVI R5, DURATION_MS

wait:
    SYS SYS_ROBOT_TIME
    TEST R7, R7
    JNZ finish
    ; Subtract the saved low word modulo 65536 for this short pulse.
    SUB R0, R4
    CMP R0, R5
    JBE wait

finish:
    MOV R6, R7
    SYS SYS_STOP
    HALT

; Approach a target while valid front range exceeds 800 mm.
; R7 is nonzero for an unusable sample or rejected output. Normal HALT releases AVM drive.
.include "../robot-abi-1.0.inc"
.equ STOP_DISTANCE_MM, 800
.equ APPROACH_POWER, 550
.entry start
start:
    MOVI R1, PORT_DISTANCE_FRONT
    MOVI R2, PROP_DISTANCE_RANGE
    MOVI R3, STOP_DISTANCE_MM
    IN R0, R1, R2
    TEST R7, R7
    JNZ stop
    CMP R0, R3
    JBE stop
    MOVI R4, PORT_MOTOR_LEFT
    MOVI R5, PORT_MOTOR_RIGHT
    MOVI R6, APPROACH_POWER
    ; The reference power and range property numbers are both zero.
    OUT R4, R2, R6
    TEST R7, R7
    JNZ stop
    OUT R5, R2, R6
    TEST R7, R7
    JNZ stop
check:
    IN R0, R1, R2
    TEST R7, R7
    JNZ stop
    CMP R0, R3
    JBE stop
    JMP check
stop:
    HALT

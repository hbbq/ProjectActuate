; Freeze and step through both OUTs, then step the arena or use Emergency stop.
; This debugger fixture intentionally preserves direct drive commands. Inspect R7 after each OUT.
.include "../robot-abi-1.0.inc"
.entry start
start:
    MOVI R0, PORT_MOTOR_LEFT
    MOVI R1, PROP_MOTOR_POWER
    MOVI R2, 450
    OUT R0, R1, R2
    MOVI R0, PORT_MOTOR_RIGHT
    OUT R0, R1, R2
hold:
    JMP hold

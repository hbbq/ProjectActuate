; Freeze and step SYS to start a DriveFor. Inspect R7 and the active operation.
; The loop gives the debugger an operation to resume or cancel.
.include "../robot-abi-1.0.inc"
.entry start
start:
    MOVI R0, 1000
    MOVI R1, 450
    SYS SYS_DRIVE_FOR
hold:
    JMP hold

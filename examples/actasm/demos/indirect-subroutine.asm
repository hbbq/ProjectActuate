; Call the address in R3, then return to HALT with R0 incremented.
.entry start
start:
    MOVI R3, increment
    CALLR R3
    HALT
increment:
    INC R0
    RET

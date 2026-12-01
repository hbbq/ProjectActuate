; Save seven on the stack, call a subroutine, and restore the saved word in R1.
.entry start
start:
    MOVI R0, 7
    PUSH R0
    CALL increment
    POP R1
    HALT
increment:
    INC R0
    RET

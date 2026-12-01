; Count from zero to five.
.entry start
start:
    MOVI R0, 0
    MOVI R1, 5
again:
    INC R0
    CMP R0, R1
    JNZ again
    HALT

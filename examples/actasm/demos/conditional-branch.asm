; Signed less-than sets R2 to one.
.entry start
start:
    MOVI R0, 3
    MOVI R1, 8
    CMP R0, R1
    JL less
    MOVI R2, 0
    HALT
less:
    MOVI R2, 1
    HALT

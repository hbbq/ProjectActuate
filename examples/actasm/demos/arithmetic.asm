; Add and multiply two words. R0 ends at 60.
.entry start
start:
    MOVI R0, 7
    MOVI R1, 5
    ADD R0, R1
    MUL R0, R1
    HALT

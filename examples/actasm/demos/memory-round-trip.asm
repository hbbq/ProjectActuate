; Store a word in RAM, load it back, then load its high byte by pointer.
.equ SLOT, 0100h
.entry start
start:
    MOVI R0, BEEFh
    STWA R0, SLOT
    LDWA R1, SLOT
    MOVI R2, SLOT + 1
    LDB R3, R2
    HALT

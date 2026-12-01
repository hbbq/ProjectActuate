; Reserve an aligned local word, then restore the original SP from R6.
.equ WORD_BYTES, 2
.entry start
start:
    GETSP R6
    MOV R5, R6
    MOVI R1, WORD_BYTES
    SUB R5, R1
    SETSP R5
    MOVI R2, 1234h
    STW R5, R2
    LDW R3, R5
    SETSP R6
    HALT

; Walk three initialized words and store their sum in a reserved RAM variable.
; The entry starts at 0040h even though the data starts at 0000h.
.equ WORD_BYTES, 2
.entry start

samples:
    .word 7, -2, 0b101
samples_end:
    .align WORD_BYTES
result:
    .space WORD_BYTES

.org 0040h
start:
    MOVI R0, samples
    MOVI R1, samples_end
    MOVI R2, WORD_BYTES
    MOVI R3, 0
next:
    LDW R4, R0
    ADD R3, R4
    ADD R0, R2
    CMP R0, R1
    JNZ next
    STWA R3, result
    HALT

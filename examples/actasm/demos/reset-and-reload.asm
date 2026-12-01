; Write the HALT opcode over the first instruction.
; Reset CPU keeps the patch. Reload program restores MOVI.
.equ HALT_OPCODE, 01h
.entry start
start:
    MOVI R0, HALT_OPCODE
    STBA R0, start
    HALT

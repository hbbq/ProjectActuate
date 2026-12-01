# AVM-16 ISA 1.1

AVM-16 is an instruction-level virtual processor. Each instruction operates on virtual registers and memory and retires atomically. The opcode table and decoder share [AvmInstructionSet](../avm/AvmInstructionSet.cs). Bytecode is raw addressable bytes. ISA version and entry address are external to the byte stream. The laboratory loads raw bytes at zero. An ActASM program image can specify an independent entry address without changing its machine-code bytes. ISA 1.1 adds GETSP, SETSP, and CALLR at previously unassigned opcodes. Every valid ISA 1.0 instruction retains its encoding, timing, and behavior. [Program images](ACTASM.md#program-image)

## State, memory, and execution

- Eight 16-bit registers R0–R7, a 16-bit program counter PC, a 16-bit stack pointer SP, and four flags. Flag bits are Z=1, C=2, N=4, and V=8.
- RAM is byte-addressed, unified and writable. The profile installs an even 256–65,536 bytes starting at address zero. Every installed byte may hold instructions or data. Words are little-endian and may start at odd addresses. Fetch and data spans must fit entirely inside installed memory. Neither span wraps.
- A new processor has zeroed RAM, entry zero, and status Paused. Loading a nonempty image requires the entire image to fit. A raw program load clears RAM, copies its bytes at the load address and uses that address as its entry. An initial RAM image is copied at zero and supplies its own entry within the image. Either load resets execution state. An invalid load preserves state.
- Reset clears registers, flags, fault, and counters. It restores PC to the last load entry, SP to the empty-stack sentinel, and status to Paused. Current RAM, including modified instructions, stays in place. The normal paused editor can change a register, PC, SP, or an installed byte. Register and address ranges apply.
- SP points to the top stack word. Its valid unsigned values are even byte addresses from zero through installed memory size minus two, inclusive. The upper endpoint is the empty-stack sentinel and the reset value. It is 0xFFFE with 65,536 bytes or 0x00FE with 256 bytes. Push predecrements SP by two and writes a little-endian word. Pop reads at SP and postincrements it by two. SP zero represents a full stack. Overflow means another push would cross zero. Underflow means a pop or return finds the empty sentinel. The final two installed bytes remain addressable RAM outside the stack.
- SETSP changes the pointer alone. Lowering SP can reserve aligned stack-local space and restoring a saved SP releases it. Software must initialize locals, preserve return addresses, and avoid overrunning its stack into other data or code. A valid SP says nothing about the values currently stored there. The full profile has space for up to 32,767 stack words.
- Run enables bounded slices. Pause preserves state. Step retires at most one instruction from Paused and leaves it Paused unless Halted or Faulted. HALT retires, advances PC, and makes the processor Halted. Reset or load makes it executable again.
- Sequential PC advances by encoded length modulo 65,536. An instruction ending at FFFF can leave PC at 0000 in the full profile. An instruction's own bytes cannot cross the end of RAM. In a smaller profile a successful instruction can leave PC just outside installed memory. The next fetch faults. Taken control transfers require an installed target. An untaken conditional branch performs no target access.
- Every fetch starts at the current PC. An address inside a previously decoded operand is eligible. The same bytes decode under the same rules even after writes to code or edits to PC.

## Encoding and execution tables

Numbers in opcode columns are hexadecimal. Each explicit register is one byte in 00–07. `u16` and `addr` each occupy two bytes, low then high. The opcode is always first. Ranges and mnemonic letter case are display conventions. Encodings outside the listed table are invalid. Operand columns are in encoded byte order. Unless a row changes flags, it preserves them. All rows use sequential PC unless the effect says otherwise. Cycle costs are fixed.

| Opcode | Mnemonic | Operand encoding | Bytes | Cycles | Effect |
| --- | --- | --- | ---: | ---: | --- |
| 00 | NOP | — | 1 | 1 | Advance only. |
| 01 | HALT | — | 1 | 1 | Enter Halted. |
| 10 | MOV | d, s | 3 | 1 | R[d] ← R[s]. |
| 11 | MOVI | d, u16 | 4 | 1 | R[d] ← immediate. |
| 12 | LDB | d, a | 3 | 2 | R[d] ← unsigned byte at R[a]. |
| 13 | LDW | d, a | 3 | 2 | R[d] ← word at R[a]. |
| 14 | STB | a, s | 3 | 2 | Write low byte of R[s] at R[a]. |
| 15 | STW | a, s | 3 | 2 | Write R[s] as a word at R[a]. |
| 16 | LDBA | d, addr | 4 | 2 | R[d] ← unsigned byte at literal address. |
| 17 | LDWA | d, addr | 4 | 2 | R[d] ← word at literal address. |
| 18 | STBA | s, addr | 4 | 2 | Write low byte of R[s] at literal address. |
| 19 | STWA | s, addr | 4 | 2 | Write R[s] as a word at literal address. |
| 1A | GETSP | d | 2 | 1 | Copy the current SP to R[d]. |
| 1B | SETSP | s | 2 | 1 | Copy R[s] to SP if it is even and at most the empty-stack sentinel. Otherwise fault with InvalidStackPointer. |

Binary arithmetic takes original R[d]=a and R[s]=b. Unary arithmetic takes original R[d]=a. C-in is 1 if C was set and 0 otherwise. Results store the low 16 bits unless stated. Arithmetic sets Z if the stored or tested word is zero and N from bit 15.

| Opcode | Mnemonic | Operands | Bytes | Cycles | Effect and C/V |
| --- | --- | --- | ---: | ---: | --- |
| 20 | ADD | d, s | 3 | 1 | a+b. C on unsigned carry. V on signed overflow. |
| 21 | ADC | d, s | 3 | 1 | a+b+C-in. C and V from the full sum. |
| 22 | SUB | d, s | 3 | 1 | a−b. C is 1 for no unsigned borrow. V on signed overflow. |
| 23 | SBC | d, s | 3 | 1 | a−b−(1−C-in). C is 1 for no unsigned borrow. V from the full difference. |
| 24 | MUL | d, s | 3 | 3 | Low word of a×b. C if unsigned product exceeds 65535. V if signed product is outside −32768…32767. |
| 25 | DIV | d, s | 3 | 3 | Unsigned quotient. C=V=0. |
| 26 | MOD | d, s | 3 | 3 | Unsigned remainder. C=V=0. |
| 27 | INC | d | 2 | 1 | a+1, flags as ADD. |
| 28 | DEC | d | 2 | 1 | a−1, flags as SUB. |
| 29 | NEG | d | 2 | 1 | 0−a, flags as SUB. |
| 2A | SDIV | d, s | 3 | 3 | Signed quotient truncates toward zero. C=0. V only for −32768 ÷ −1, which wraps to 8000. |
| 2B | SMOD | d, s | 3 | 3 | Signed remainder follows dividend sign or is zero. C=V=0, including −32768 % −1. |
| 30 | AND | d, s | 3 | 1 | Bitwise a AND b. C=V=0. |
| 31 | OR | d, s | 3 | 1 | Bitwise a OR b. C=V=0. |
| 32 | XOR | d, s | 3 | 1 | Bitwise a XOR b. C=V=0. |
| 33 | SHL | d, s | 3 | 1 | Logical left shift. |
| 34 | SHR | d, s | 3 | 1 | Logical right shift. |
| 35 | SAR | d, s | 3 | 1 | Arithmetic right shift, replicating sign. |
| 36 | NOT | d | 2 | 1 | Bitwise complement of a. C=V=0. |
| 37 | CMP | d, s | 3 | 1 | Set flags as SUB without writing a register. |
| 38 | TEST | d, s | 3 | 1 | Set flags as AND without writing a register. |

Signed arithmetic interprets register words as two's complement. Signed overflow tests the mathematical signed result against the signed range. Division and remainder instructions fault on a zero divisor. Shift count is b AND 000F. A zero count leaves the word and all flags in place. Otherwise shifted-out bits are discarded, C is the last original bit shifted out, V=0, and Z and N reflect the result.

| Opcode | Mnemonic | Operands | Bytes | Cycles | PC or stack effect |
| --- | --- | --- | ---: | ---: | --- |
| 40 | JMP | addr | 3 | 1 | Always set PC to addr. |
| 41 | JZ | addr | 3 | 1 | Branch if Z. |
| 42 | JNZ | addr | 3 | 1 | Branch if !Z. |
| 43 | JC | addr | 3 | 1 | Branch if C. Also unsigned ≥ after CMP. |
| 44 | JNC | addr | 3 | 1 | Branch if !C. Also unsigned < after CMP. |
| 45 | JN | addr | 3 | 1 | Branch if N. |
| 46 | JNN | addr | 3 | 1 | Branch if !N. |
| 47 | JV | addr | 3 | 1 | Branch if V. |
| 48 | JNV | addr | 3 | 1 | Branch if !V. |
| 49 | JBE | addr | 3 | 1 | Branch if !C or Z. Unsigned ≤ after CMP. |
| 4A | JA | addr | 3 | 1 | Branch if C and !Z. Unsigned > after CMP. |
| 4B | JL | addr | 3 | 1 | Branch if N≠V. Signed < after CMP. |
| 4C | JLE | addr | 3 | 1 | Branch if N≠V or Z. Signed ≤ after CMP. |
| 4D | JG | addr | 3 | 1 | Branch if N=V and !Z. Signed > after CMP. |
| 4E | JGE | addr | 3 | 1 | Branch if N=V. Signed ≥ after CMP. |
| 4F | JMPR | a | 2 | 1 | Set PC to R[a]. |
| 50 | PUSH | s | 2 | 2 | Push R[s]. |
| 51 | POP | d | 2 | 2 | Pop word into R[d]. |
| 52 | CALL | addr | 3 | 2 | Push sequential return PC, then set PC to addr. |
| 53 | RET | — | 1 | 2 | Pop an installed target into PC. An invalid target leaves the stack in place. |
| 54 | CALLR | a | 2 | 2 | Push sequential return PC, then set PC to the address in R[a]. |
| 70 | IN | d, a, p | 4 | 2 | Read host component R[a] and property R[p]. Write value to R[d] and status to R7. d is restricted to R0–R6. |
| 71 | OUT | a, p, s | 4 | 2 | Write R[s] to host component R[a] and property R[p]. Write status to R7. |
| 72 | SYS | u16 | 3 | 2 | Call the host service with a snapshot of R0–R7 and commit the returned register words. |

A branch not taken uses sequential PC. CALL and CALLR validate the destination first and check stack space before any write. Any byte address in installed RAM is a valid destination, including odd addresses. The next fetch decodes the target bytes. RET validates the pop and target before advancing SP. IN/OUT input operands are the words at instruction entry, even when operands alias a destination. The generic external interface takes 16-bit component, property, and service numbers. With no host attached, IN gives zero and status 1. OUT and SYS set R7 to 1, leaving other registers in place. [External interface and robot ABI](AVM-16-ROBOT-ABI.md)

## Faults and budget

Invalid opcode, invalid register encoding, a PC outside RAM, truncated fetch, data address outside installed RAM, taken destination outside RAM, invalid stack-pointer assignment, stack overflow or underflow, zero divisor, and ordinary host callback failures enter Faulted. The fault records its code, PC and reason. A fault leaves PC at the faulting instruction with pre-instruction registers, flags, SP and RAM, and retires no counters. SYS callbacks work on scratch register words. If a callback already caused effects outside the processor, it is the host's responsibility to handle them. Processor faults are contained in virtual state.

Every retired instruction, including HALT, adds one to the instruction count and its listed cost to cycles. Bounded execution respects remaining cycle and instruction limits. A decoded instruction that costs more than available credit is deferred. An attempted malformed fetch with positive credit traps even though it cannot retire cycles. The external interface returns immediately. Programs may poll an ongoing operation across slices while physics and sensors advance. The simulator schedules slices and implements debugger controls around the portable execution core. [Simulator timing and robot ABI](AVM-16-ROBOT-ABI.md)

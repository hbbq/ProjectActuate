# ActASM language and command-line reference

ActASM assembles AVM-16 ISA 1.1 source to a zero-based initial RAM image with an entry address. Each instruction produces the corresponding machine instruction. The assembler resolves source directives before the processor sees the image. [AVM-16 instruction table](AVM-16-ISA.md)

## Statements and operands

Source is interpreted one line at a time. A line may contain labels ending in `:`, followed by one instruction or directive. Whitespace is ignored between tokens. Commas separate operands. A semicolon starts a comment outside a quoted include path.

Mnemonics, directives, registers, and symbol references are case-insensitive. Labels and constants share a global namespace across the root source and its includes. Names use ASCII letters, digits and underscores and start with a letter or underscore. Register-shaped names such as `R6` and `R10`, and hexadecimal literal spellings such as `BEEFh`, are reserved. Each symbol is defined once.

Registers are written `R0` through `R7`. Use the ISA operand order. Register-indirect loads and stores take register operands such as `LDW R0, R2` and `STW R2, R0`. Use the absolute forms, such as `LDWA R0, result`, for a literal or symbolic address. DIV and SDIV remain distinct instructions. IN requires R0–R6 as its destination because R7 carries status.

## Integers and expressions

Decimal (`123`), prefixed hexadecimal (`0xBEEF`), suffixed hexadecimal (`BEEFh`), and prefixed binary (`0b1011`) are supported. Prefixes and suffixes are case-insensitive. A leading `+` or `-` is a unary operation. Digits are written without separators.

From highest to lowest precedence, the operators are:

| Precedence | Operators |
| --- | --- |
| 1 | Parentheses `(…)` |
| 2 | Unary `+`, `-`, `~` |
| 3 | `*`, `/`, `%` |
| 4 | `+`, `-` |
| 5 | `<<`, `>>` |
| 6 | `&` |
| 7 | `^` |
| 8 | `\|` |

Binary operators of the same precedence associate left to right. Evaluation uses signed 64-bit integers. Each literal's unsigned magnitude must fit in the positive signed 64-bit range. Arithmetic overflow and division by zero are errors. Division truncates toward zero. Remainder follows the dividend sign or is zero. Right shift sign-extends. Shifts require a count from 0 through 63, and left shift checks signed overflow.

| Context | Accepted value |
| --- | --- |
| MOVI and .word | −32768 through 65535 |
| .byte | −128 through 255 |
| Literal addresses, SYS number, .entry and .org | 0 through 65535 |
| .space | 0 through 65536, subject to available address space |
| .align | A power of two from 1 through 65536 |

Accepted negative values encode to their 8-bit or 16-bit two’s-complement bit patterns. Words are little-endian. Values outside a context's range produce an error.

## Directives and placement

| Directive | Effect |
| --- | --- |
| `.equ NAME, expression` | Define a constant without emitting bytes. |
| `.include "path"` | Expand the named file at the directive, resolving relative paths from the containing file. Quotes enclose the literal path. |
| `.byte expression, …` | Emit one byte for each expression. |
| `.word expression, …` | Emit one little-endian word for each expression. |
| `.space count` | Reserve and initialize that many bytes to zero. |
| `.org address` | Move the placement cursor. It can move backward into an unused range. |
| `.align boundary` | Reserve enough zero bytes to reach the next address divisible by the boundary. An already aligned address needs no padding. |
| `.entry expression` | Set the execution entry once, independently of placement. |

Placement begins at zero. Labels bind to the current address. Instructions, declarations, storage and alignment padding claim their ranges. An overlap is an error. Gaps introduced by .org are zero-filled up to the highest claimed byte. A final unused origin does not extend the image.

Instructions, declarations, and .entry can refer to forward labels and constants. To determine layout, .org, .space and .align can use constants declared later if their dependencies can already be resolved. Label dependencies for these directives must have addresses assigned earlier in source order. Cycles, missing symbols and unplaceable layout dependencies produce errors.

By default, the first emitted instruction in source order supplies the entry. When there are only data declarations, the first emitted byte supplies it. Explicit entries must name a claimed byte, including one emitted by a data directive or within another instruction. The CPU decodes from the actual entry. An unused .org gap or an empty output cannot serve as the entry.

The CLI and lab provide filesystem include resolution. A caller of the engine-independent library supplies a resolver that receives absolute native paths. The active include chain detects circular paths, with a limit of 64 files deep. Including a file again expands it again in the shared symbol namespace. Assembly has no conditional inclusion or macro expansion.

## Program image

A `ProgramImage` holds ISA version, entry, the required byte span and initial RAM contents. The span runs from address zero through the highest claimed byte. The loader checks the entire span against installed memory before touching RAM. A valid load clears RAM, copies the initial image, and resets the CPU to the specified entry. CPU reset retains live RAM. Program reload goes back to the initial contents, including initialized data.

Raw binary output contains exactly the payload. It has no entry field, source information or version header. With a nonzero entry, use an AVMI image or supply the reported entry to the loader.

AVMI version 1 provides a minimal file envelope for those same bytes. It has a 14-byte header and an exact-length payload.

| File offset | Size | Meaning |
| ---: | ---: | --- |
| 0 | 4 | ASCII `AVMI` |
| 4 | 1 | Container version, currently 1 |
| 5 | 1 | ISA major, currently 1 |
| 6 | 1 | ISA minor, currently 1 |
| 7 | 1 | Reserved, zero |
| 8 | 2 | Entry address, little-endian |
| 10 | 4 | Payload length, little-endian, 1–65536 |
| 14 | Length | Initial RAM bytes starting at address zero |

The loader rejects malformed lengths, an entry outside the payload, and unsupported format or ISA versions. This envelope has no relocations or debug information. In the laboratory, **Open image** loads an AVMI file into the paused CPU. Source highlighting is available when loading a build directly from the ActASM editor.

## Debug map

Debug information is optional and separate from executable bytes. The assembler can return it in memory, and the CLI can export JSON with `SchemaVersion: 1`, ISA version, entry, required span and a `Debug` object.

- `Files` keeps source snapshots, absolute paths and inclusion sites. Source line and column coordinates are one-based. The root file has no includer and its include line is zero.
- `Symbols` contains resolved integer values, symbol categories and declaration sites.
- `Entries` follows source order and records each emitted instruction or data region. It includes the source text and position, start address, byte length, instruction marker and original bytes. JSON stores the bytes as base64.

The CPU Source view highlights the original line associated with PC. Its status distinguishes an original instruction, an operand byte, a data region and unmapped memory. At an original instruction boundary it compares the corresponding live bytes with the original encoding. The CPU decodes live bytes independently in all cases. Editing the assembly document leaves the loaded source snapshot intact.

## Command line

The standalone tool only needs the .NET 10 SDK.

```powershell
dotnet run --project tools/actasm/ActAsmCli.csproj -- assemble examples/actasm/arrays-and-variables.asm -o array.avm --listing array.lst --symbols array.sym --map array.map.json --hex array.hex
dotnet run --project tools/actasm/ActAsmCli.csproj -- assemble examples/actasm/checked-motor-pulse.asm -o motor.bin
dotnet run --project tools/actasm/ActAsmCli.csproj -- disassemble array.avm --start 0x40 --length 12
dotnet run --project tools/actasm/ActAsmCli.csproj -- disassemble array.avm --source
```

The `.avm` extension selects AVMI. All other extensions select raw bytes. Use `--image` or `--raw` to choose explicitly for either command. Disassembly uses the entire payload by default and accepts decimal or `0x` address and length options. Listing output includes source locations, addresses and a byte preview for each emitted region. The hex export contains space-separated byte values.

The disassembler labels decoded bytes with addresses and encoded values. Invalid opcodes, invalid register encodings and truncated instructions emit a single `.byte` with a diagnostic and continue at the next byte. Valid code can reassemble from `--source` output. This mode retains the image entry when it lies in the selected range and emits an origin for nonzero starts. A linear sweep has no knowledge of the intended instruction boundaries or whether an address holds code, data or a gap. It cannot reconstruct the original labels, include structure or declarations.

Exit statuses are 0 for success, 1 for assembly or input image diagnostics, 2 for invalid CLI usage, and 3 for filesystem failures. Assembler diagnostics use `file:line:column: message` on standard error. A failed assembly produces no new image or sidecar and leaves previous output files intact. Inspect the exit status to distinguish a new build from stale output.

## Examples

The demo sources reproduce the independent hand-authored bytes and entry points. The array example places data before its entry, and the checked motor pulse uses symbolic addresses, robot time and explicit status checks. [Demo sources](../examples/actasm/demos) · [Arrays and variables](../examples/actasm/arrays-and-variables.asm) · [Checked motor pulse](../examples/actasm/checked-motor-pulse.asm)

The reference robot and ABI constants are a handwritten include. They define logical ports, properties, services and status codes. The generic assembler and CPU use the instruction set independently of those assignments. [Reference include](../examples/actasm/robot-abi-1.0.inc) · [Robot ABI](AVM-16-ROBOT-ABI.md)

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using ProjectActuate.Avm;

namespace ProjectActuate.ActAsm;

public static class Assembler
{
    private static readonly Dictionary<string, AvmInstructionDefinition> Instructions =
        AvmInstructionSet.Definitions.ToDictionary(instruction => instruction.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Assemble source and resolve includes through the host-supplied callback.
    /// The callback receives absolute native paths. A null result means the file is unavailable.
    /// </summary>
    public static AssemblyResult Assemble(
        string path, string source, Func<string, string?>? readInclude = null, bool includeDebug = true)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(source);

        var diagnostics = new List<AssemblyDiagnostic>();
        var reader = new AssemblyReader(readInclude, includeDebug, diagnostics);
        reader.Read(path, source);
        if (diagnostics.Count != 0)
        {
            return new(null, diagnostics.AsReadOnly());
        }

        return new AssemblyContext(reader, diagnostics).Assemble(includeDebug);
    }

    private sealed class Symbol(Token name, Token[]? expression)
    {
        public Token Name { get; } = name;
        public Token[]? Expression { get; } = expression;
        public long? Value { get; set; }
        public bool Resolving { get; set; }
    }

    private sealed record Emission(
        CommandStatement Command, int Address, int Length, AvmInstructionDefinition? Instruction = null);

    private sealed class AssemblyContext(AssemblyReader reader, List<AssemblyDiagnostic> diagnostics)
    {
        private readonly Dictionary<string, Symbol> _symbols = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Emission> _emissions = [];
        private readonly bool[] _claimed = new bool[AvmCpu.AddressSpaceSize];
        private int _resolutionDepth;
        private int _cursor;
        private int _requiredSpan;
        private int? _firstInstruction;
        private CommandStatement? _entry;

        public AssemblyResult Assemble(bool includeDebug)
        {
            foreach (Statement statement in reader.Statements)
            {
                Collect(Declare, statement);
            }
            if (diagnostics.Count != 0)
            {
                return new(null, diagnostics.AsReadOnly());
            }

            foreach (Statement statement in reader.Statements)
            {
                Collect(Layout, statement);
            }
            if (diagnostics.Count != 0)
            {
                return new(null, diagnostics.AsReadOnly());
            }

            foreach (Symbol symbol in _symbols.Values)
            {
                Collect(name => Resolve(name), symbol.Name);
            }

            var memory = new byte[_requiredSpan];
            foreach (Emission emission in _emissions)
            {
                Collect(item => Emit(item, memory), emission);
            }

            ushort entry;
            try
            {
                entry = ResolveEntry();
            }
            catch (AssemblyException exception)
            {
                diagnostics.Add(exception.Diagnostic);
                entry = 0;
            }

            if (diagnostics.Count != 0)
            {
                return new(null, diagnostics.AsReadOnly());
            }

            DebugMap? debug = includeDebug ? BuildDebugMap(memory) : null;
            return new(new ProgramImage(entry, memory, debug), Array.Empty<AssemblyDiagnostic>());
        }

        private void Declare(Statement statement)
        {
            if (statement is LabelStatement label)
            {
                AddSymbol(new(TokenKind.Name, label.Name, label.Site), null);
            }
            else if (statement is CommandStatement { Name: ".EQU" } constant)
            {
                constant.RequireArguments(2);
                Token[] name = constant.Arguments[0];
                if (name.Length != 1 || !name[0].IsSymbol)
                {
                    throw name[0].Site.Error("Expected a symbol name as the first operand of .equ.");
                }

                AddSymbol(name[0], constant.Arguments[1]);
            }
        }

        private void AddSymbol(Token name, Token[]? expression)
        {
            if (!_symbols.TryAdd(name.Text, new Symbol(name, expression)))
            {
                SourceLocation first = _symbols[name.Text].Name.Site;
                throw name.Site.Error($"Duplicate symbol '{name.Text}', first defined in {first.File}({first.Line},{first.Column}).");
            }
        }

        private void Layout(Statement statement)
        {
            if (statement is LabelStatement label)
            {
                _symbols[label.Name].Value = _cursor;
                return;
            }

            var command = (CommandStatement)statement;
            if (Instructions.TryGetValue(command.Name, out var instruction))
            {
                var (registers, word) = OperandShape(instruction.OperandFormat);
                command.RequireArguments(registers + (word ? 1 : 0));
                _firstInstruction ??= _cursor;
                Claim(command, instruction.Length, instruction);
                return;
            }

            switch (command.Name)
            {
                case ".EQU":
                    break;
                case ".ENTRY":
                    command.RequireArguments(1);
                    if (_entry is not null)
                    {
                        throw command.Site.Error("Only one .entry directive is allowed.");
                    }

                    _entry = command;
                    break;
                case ".ORG":
                    command.RequireArguments(1);
                    _cursor = (int)Argument(command.Arguments[0], 0, ushort.MaxValue, "Origin");
                    break;
                case ".ALIGN":
                    command.RequireArguments(1);
                    int alignment = (int)Argument(command.Arguments[0], 1, AvmCpu.AddressSpaceSize, "Alignment");
                    if ((alignment & (alignment - 1)) != 0)
                    {
                        throw command.Arguments[0][0].Site.Error("Alignment must be a power of two.");
                    }

                    Claim(command, (-_cursor) & (alignment - 1));
                    break;
                case ".SPACE":
                    command.RequireArguments(1);
                    Claim(command, (int)Argument(command.Arguments[0], 0, AvmCpu.AddressSpaceSize, "Storage size"));
                    break;
                case ".BYTE":
                    LayoutData(command, 1);
                    break;
                case ".WORD":
                    LayoutData(command, 2);
                    break;
                default:
                    string category = command.Name.StartsWith('.') ? "directive" : "mnemonic";
                    throw command.Site.Error($"Unknown {category} '{command.Name}'.");
            }
        }

        private void LayoutData(CommandStatement command, int unitSize)
        {
            if (command.Arguments.Length == 0)
            {
                throw command.Site.Error($"{command.Name} requires at least one value.");
            }

            long length = (long)command.Arguments.Length * unitSize;
            if (length > AvmCpu.AddressSpaceSize)
            {
                throw command.Site.Error("Declaration exceeds the AVM-16 address space.");
            }

            Claim(command, (int)length);
        }

        private void Claim(CommandStatement command, int length, AvmInstructionDefinition? instruction = null)
        {
            if (length == 0)
            {
                return;
            }

            int address = _cursor;
            int end = address + length;
            if (end > AvmCpu.AddressSpaceSize)
            {
                throw command.Site.Error($"Output at 0x{address:X4} of {length} byte(s) exceeds the AVM-16 address space.");
            }

            Span<bool> destination = _claimed.AsSpan(address, length);
            int overlap = destination.IndexOf(true);
            _cursor = end;
            if (overlap >= 0)
            {
                throw command.Site.Error($"Output overlaps an earlier region at 0x{address + overlap:X4}.");
            }

            destination.Fill(true);
            _requiredSpan = Math.Max(_requiredSpan, end);
            _emissions.Add(new(command, address, length, instruction));
        }

        private long Resolve(Token token)
        {
            if (!_symbols.TryGetValue(token.Text, out Symbol? symbol))
            {
                throw token.Site.Error($"Undefined symbol '{token.Text}'.");
            }
            if (symbol.Value is long value)
            {
                return value;
            }
            if (symbol.Expression is null)
            {
                throw token.Site.Error($"Address of '{token.Text}' is not known here. Layout requires already placed labels.");
            }
            if (symbol.Resolving)
            {
                throw token.Site.Error($"Circular constant definition involving '{token.Text}'.");
            }
            if (_resolutionDepth >= 128)
            {
                throw token.Site.Error("Constant dependencies are nested too deeply.");
            }

            _resolutionDepth++;
            symbol.Resolving = true;
            try
            {
                long resolved = AssemblyExpression.Evaluate(symbol.Expression, Resolve);
                symbol.Value = resolved;
                return resolved;
            }
            finally
            {
                symbol.Resolving = false;
                _resolutionDepth--;
            }
        }

        private long Argument(Token[] tokens, long minimum, long maximum, string description)
        {
            long value = AssemblyExpression.Evaluate(tokens, Resolve);
            if (value < minimum || value > maximum)
            {
                throw tokens[0].Site.Error(FormattableString.Invariant(
                    $"{description} {value} is outside the range {minimum} to {maximum}."));
            }

            return value;
        }

        private ushort ResolveEntry()
        {
            if (_requiredSpan == 0)
            {
                string file = reader.RootPath;
                throw (_entry?.Site ?? new SourceLocation(file, 1, 1)).Error("Program emits no bytes.");
            }
            if (_entry is null)
            {
                return (ushort)(_firstInstruction ?? _emissions[0].Address);
            }

            Token[] operand = _entry.Arguments[0];
            int entry = (int)Argument(operand, 0, ushort.MaxValue, "Entry address");
            if (!_claimed[entry])
            {
                throw operand[0].Site.Error($"Entry address 0x{entry:X4} does not refer to an emitted byte.");
            }

            return (ushort)entry;
        }

        private void Emit(Emission emission, byte[] memory)
        {
            var command = emission.Command;
            Span<byte> output = memory.AsSpan(emission.Address, emission.Length);
            if (emission.Instruction is { } instruction)
            {
                EncodeInstruction(command, instruction, output);
                return;
            }

            switch (command.Name)
            {
                case ".BYTE":
                    for (int index = 0; index < command.Arguments.Length; index++)
                    {
                        long value = Argument(command.Arguments[index], sbyte.MinValue, byte.MaxValue, "Byte value");
                        output[index] = unchecked((byte)value);
                    }
                    break;
                case ".WORD":
                    for (int index = 0; index < command.Arguments.Length; index++)
                    {
                        long value = Argument(command.Arguments[index], short.MinValue, ushort.MaxValue, "Word value");
                        BinaryPrimitives.WriteUInt16LittleEndian(output[(index * 2)..], unchecked((ushort)value));
                    }
                    break;
            }
        }

        private void EncodeInstruction(CommandStatement command, AvmInstructionDefinition instruction, Span<byte> output)
        {
            output[0] = instruction.Opcode;
            var (registerCount, word) = OperandShape(instruction.OperandFormat);
            for (int index = 0; index < registerCount; index++)
            {
                output[index + 1] = EncodeRegister(command.Arguments[index]);
            }
            if (word)
            {
                bool immediate = instruction.Name == "MOVI";
                long value = Argument(command.Arguments[^1], immediate ? short.MinValue : 0, ushort.MaxValue,
                    immediate ? "Immediate" : "Address or service number");
                BinaryPrimitives.WriteUInt16LittleEndian(output[(registerCount + 1)..], unchecked((ushort)value));
            }

            var decoded = AvmInstructionSet.Decode(output, 0);
            if (!decoded.Valid)
            {
                SourceLocation site = registerCount == 0 ? command.Site : command.Arguments[0][0].Site;
                throw site.Error(decoded.Text);
            }
        }

        private static byte EncodeRegister(Token[] operand)
        {
            Token token = operand[0];
            if (operand.Length != 1 || token.Kind != TokenKind.Name || token.Text.Length != 2 ||
                token.Text[0] is not ('R' or 'r') || token.Text[1] is < '0' or > '7')
            {
                throw token.Site.Error($"Expected a register R0–R7, found '{token.Text}'.");
            }

            return (byte)(token.Text[1] - '0');
        }

        private DebugMap BuildDebugMap(byte[] memory)
        {
            var symbols = _symbols.Values.OrderBy(symbol => symbol.Name.Text, StringComparer.OrdinalIgnoreCase)
                .Select(symbol => new ResolvedSymbol(symbol.Name.Text, symbol.Value!.Value, symbol.Expression is null,
                    symbol.Name.Site.File, symbol.Name.Site.Line, symbol.Name.Site.Column));
            var entries = _emissions.Select(emission =>
            {
                var (location, text, _, _) = emission.Command;
                return new ListingEntry(location.File, location.Line, location.Column, text, emission.Address,
                    emission.Length, emission.Instruction is not null, memory.AsSpan(emission.Address, emission.Length).ToArray());
            });
            return new(reader.Files, symbols, entries);
        }

        private void Collect<T>(Action<T> action, T item)
        {
            try
            {
                action(item);
            }
            catch (AssemblyException exception)
            {
                diagnostics.Add(exception.Diagnostic);
            }
        }
    }

    private static (int Registers, bool Word) OperandShape(AvmOperandFormat format) => format switch
    {
        AvmOperandFormat.None => (0, false),
        AvmOperandFormat.Register => (1, false),
        AvmOperandFormat.RegisterPair => (2, false),
        AvmOperandFormat.RegisterTriple => (3, false),
        AvmOperandFormat.Word => (0, true),
        AvmOperandFormat.RegisterWord => (1, true),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };
}
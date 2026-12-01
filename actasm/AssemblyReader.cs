using System;
using System.Collections.Generic;
using System.IO;

namespace ProjectActuate.ActAsm;

internal abstract record Statement(SourceLocation Site, string Text);
internal sealed record LabelStatement(SourceLocation Site, string Text, string Name) : Statement(Site, Text);
internal sealed record CommandStatement(
    SourceLocation Site, string Text, string Name, Token[][] Arguments) : Statement(Site, Text)
{
    public void RequireArguments(int count)
    {
        if (Arguments.Length != count)
        {
            throw Site.Error($"{Name} expects {count} operand(s), found {Arguments.Length}.");
        }
    }
}

internal sealed class AssemblyReader(Func<string, string?>? readInclude, bool includeDebug, List<AssemblyDiagnostic> diagnostics)
{
    private readonly HashSet<string> _active = new(PathComparer);
    private readonly Dictionary<string, string> _sources = new(PathComparer);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public string RootPath { get; private set; } = "";
    public List<Statement> Statements { get; } = [];
    public List<SourceFile> Files { get; } = [];

    public void Read(string path, string source)
    {
        var site = new SourceLocation(path, 1, 1);
        try
        {
            string fullPath = RootPath = GetFullPath(path, site);
            _sources.Add(fullPath, source);
            ReadFile(fullPath, source, null);
        }
        catch (AssemblyException exception)
        {
            diagnostics.Add(exception.Diagnostic);
        }
    }

    private void ReadFile(string path, string source, SourceLocation? includedFrom)
    {
        _active.Add(path);
        if (includeDebug)
        {
            Files.Add(new(path, source, includedFrom?.File, includedFrom?.Line ?? 0));
        }

        using var contents = new StringReader(source);
        int line = 0;
        while (contents.ReadLine() is { } text)
        {
            line++;
            try
            {
                ReadLine(path, line, text);
            }
            catch (AssemblyException exception)
            {
                diagnostics.Add(exception.Diagnostic);
            }
        }

        _active.Remove(path);
    }

    private void ReadLine(string file, int line, string text)
    {
        Token[] tokens = AssemblyLexer.ReadLine(file, line, text);
        int cursor = 0;
        while (cursor + 1 < tokens.Length && tokens[cursor + 1].Is(":"))
        {
            Token label = tokens[cursor];
            if (!label.IsSymbol)
            {
                throw label.Site.Error($"Invalid label name '{label.Text}'.");
            }

            Statements.Add(new LabelStatement(label.Site, text, label.Text));
            cursor += 2;
        }

        if (cursor == tokens.Length)
        {
            return;
        }

        Token instruction = tokens[cursor++];
        if (instruction.Kind != TokenKind.Name)
        {
            throw instruction.Site.Error($"Expected a mnemonic or directive, found '{instruction.Text}'.");
        }

        string name = instruction.Text.ToUpperInvariant();
        if (name == ".INCLUDE")
        {
            ReadInclude(instruction.Site, tokens.AsSpan(cursor));
            return;
        }

        Token[][] arguments = SplitArguments(tokens.AsSpan(cursor));
        Statements.Add(new CommandStatement(instruction.Site, text, name, arguments));
    }

    private void ReadInclude(SourceLocation site, ReadOnlySpan<Token> arguments)
    {
        if (arguments.Length != 1 || arguments[0].Kind != TokenKind.String ||
            string.IsNullOrWhiteSpace(arguments[0].Text))
        {
            throw site.Error("Expected .include followed by one quoted file path.");
        }

        Token request = arguments[0];
        string path = GetFullPath(request.Text, request.Site, Path.GetDirectoryName(site.File));
        if (_active.Contains(path))
        {
            throw request.Site.Error($"Circular include of '{path}'.");
        }
        if (_active.Count >= 64)
        {
            throw request.Site.Error("Include nesting exceeds 64 source files.");
        }

        if (!_sources.TryGetValue(path, out string? source))
        {
            try
            {
                source = readInclude?.Invoke(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw request.Site.Error($"Cannot read include '{path}': {exception.Message}");
            }

            if (source is null)
            {
                throw request.Site.Error($"Include file not found or unavailable: '{path}'.");
            }

            _sources.Add(path, source);
        }

        ReadFile(path, source, site);
    }

    private static string GetFullPath(string path, SourceLocation site, string? basePath = null)
    {
        try
        {
            return basePath is null ? Path.GetFullPath(path) : Path.GetFullPath(path, basePath);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            throw site.Error($"Invalid source path '{path}': {exception.Message}");
        }
    }

    private static Token[][] SplitArguments(ReadOnlySpan<Token> tokens)
    {
        if (tokens.IsEmpty)
        {
            return [];
        }

        var arguments = new List<Token[]>();
        int start = 0;
        for (int index = 0; index < tokens.Length; index++)
        {
            if (!tokens[index].Is(","))
            {
                continue;
            }

            if (start == index)
            {
                throw tokens[index].Site.Error("Missing operand before ','.");
            }

            arguments.Add(tokens[start..index].ToArray());
            start = index + 1;
        }

        if (start == tokens.Length)
        {
            throw tokens[^1].Site.Error("Missing operand after ','.");
        }

        arguments.Add(tokens[start..].ToArray());
        return arguments.ToArray();
    }
}
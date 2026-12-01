using Godot;
using ProjectActuate.ActAsm;
using ProjectActuate.Avm;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ProjectActuate;

public partial class LaboratoryPanel
{
    private const string NewAssemblySource = ".entry start\n\nstart:\n    HALT\n";
    private readonly List<string> _asmExamplePaths = [];
    private TabContainer _asmTabs = null!;
    private CodeEdit _asmEditor = null!;
    private OptionButton _asmExamples = null!;
    private OptionButton _asmResultView = null!;
    private TextEdit _asmOutput = null!;
    private Label _asmDocument = null!;
    private Label _asmBuild = null!;
    private Label _asmLoaded = null!;
    private Button _asmLoad = null!;
    private FileDialog _asmFileDialog = null!;
    private ConfirmationDialog _asmDiscardDialog = null!;
    private Action? _asmReplaceConfirmed;
    private string? _asmPath;
    private string _asmSavedText = NewAssemblySource;
    private bool _asmIsExample;
    private ProgramImage? _asmBuiltImage;
    private string _asmBuiltPath = "";
    private string _asmBuiltText = "";
    private string _asmDiagnostics = "Assemble the editor source to check it.";
    private string _asmListing = "";
    private bool _asmBuildFailed;
    private int _asmBuildNumber;
    private ProgramImage? _asmLoadedBuildImage;
    private int _asmLoadedBuildNumber;

    private Label _cpuSourceStatus = null!;
    private CodeEdit _cpuOriginalSource = null!;
    private DebugMap? _shownSourceMap;
    private string? _shownSourceFile;
    private int _highlightedSourceLine = -1;

    private static string AssemblyExamplesDirectory =>
        ProjectSettings.GlobalizePath("res://examples/actasm");

    private string AssemblyDocumentPath =>
        _asmPath ?? Path.Combine(AssemblyExamplesDirectory, "untitled.asm");

    private bool BuildMatchesEditor =>
        _asmBuiltImage is not null && !_asmBuildFailed &&
        _asmBuiltPath == AssemblyDocumentPath && _asmBuiltText == _asmEditor.Text;

    private void BuildActAsmPage(TabContainer tabs)
    {
        _asmTabs = tabs;
        var page = new VBoxContainer { Name = "ActASM" };
        page.AddThemeConstantOverride("separation", 5);
        tabs.AddChild(page);

        _asmDocument = ActAsmStatusLabel(page, "Document", Ink);
        var files = new HBoxContainer { Name = "Files" };
        page.AddChild(files);
        var create = MakeButton("New", "New", false);
        create.Pressed += () => ReplaceAssemblyDocument(() => SetAssemblyDocument(NewAssemblySource));
        files.AddChild(create);
        var open = MakeButton("Open", "Open…", false);
        open.Pressed += () => ReplaceAssemblyDocument(() => ShowAssemblyFileDialog(save: false));
        files.AddChild(open);
        var save = MakeButton("Save", "Save", false);
        save.Pressed += SaveAssemblyDocument;
        files.AddChild(save);

        var imageChooser = new FileDialog
        {
            Name = "ImageFile",
            Title = "Open AVM image",
            Access = FileDialog.AccessEnum.Filesystem,
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Filters = ["*.avm; AVM executable image"],
        };
        imageChooser.FileSelected += OpenExecutableImage;
        page.AddChild(imageChooser);
        var openImage = MakeButton("OpenImage", "Open image…", false);
        openImage.TooltipText = "Load an exported .avm file into the CPU and stay paused.";
        openImage.Pressed += () =>
        {
            imageChooser.CurrentDir = Path.GetDirectoryName(AssemblyDocumentPath)!;
            imageChooser.PopupCenteredRatio(0.7f);
        };
        files.AddChild(openImage);

        _asmExamples = new OptionButton { Name = "Examples", FocusMode = FocusModeEnum.None, FitToLongestItem = false };
        _asmExamples.AddThemeFontSizeOverride("font_size", 13);
        _asmExamples.AddItem("Open an example…");
        _asmExamples.SetItemDisabled(0, true);
        AddAssemblyExamples(Path.Combine(AssemblyExamplesDirectory, "demos"));
        AddAssemblyExamples(AssemblyExamplesDirectory);
        _asmExamples.Select(0);
        _asmExamples.ItemSelected += index =>
        {
            _asmExamples.Select(0);
            if (index > 0 && index <= _asmExamplePaths.Count)
            {
                string path = _asmExamplePaths[(int)index - 1];
                ReplaceAssemblyDocument(() => OpenAssemblyDocument(path, example: true));
            }
        };
        page.AddChild(_asmExamples);

        _asmEditor = MakeAssemblyCodeEdit("Editor", 240, editable: true);
        _asmEditor.Text = NewAssemblySource;
        _asmEditor.TextChanged += RefreshActAsm;
        page.AddChild(_asmEditor);

        var actions = new HBoxContainer { Name = "Actions" };
        page.AddChild(actions);
        var assemble = MakeButton("Assemble", "Assemble", true);
        assemble.Pressed += AssembleEditor;
        actions.AddChild(assemble);
        _asmLoad = MakeButton("Load", "Load into CPU", false);
        _asmLoad.Pressed += LoadAssemblyBuild;
        actions.AddChild(_asmLoad);
        _asmLoad.TooltipText = "Load the build matching this editor document. Execution stays paused.";

        _asmBuild = ActAsmStatusLabel(page, "Build", Teal);
        var cpu = new HBoxContainer { Name = "Cpu" };
        page.AddChild(cpu);
        _asmLoaded = ActAsmStatusLabel(cpu, "Loaded", Muted);
        _asmLoaded.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var controls = MakeButton("Controls", "CPU controls", false);
        controls.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        controls.Pressed += () => ShowAssemblyCpuControls(showSource: false);
        cpu.AddChild(controls);

        _asmResultView = new OptionButton { Name = "ResultView", FocusMode = FocusModeEnum.None };
        _asmResultView.AddThemeFontSizeOverride("font_size", 13);
        _asmResultView.AddItem("Diagnostics");
        _asmResultView.AddItem("Assembly listing");
        _asmResultView.ItemSelected += _ => ShowAssemblyResult();
        page.AddChild(_asmResultView);
        _asmOutput = new TextEdit
        {
            Name = "Output",
            Editable = false,
            CustomMinimumSize = new Vector2(0, 142),
        };
        StyleAssemblyText(_asmOutput);
        page.AddChild(_asmOutput);

        _asmFileDialog = new FileDialog
        {
            Name = "SourceFile",
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = ["*.asm, *.inc; ActASM source"],
        };
        _asmFileDialog.FileSelected += path =>
        {
            if (_asmFileDialog.FileMode == FileDialog.FileModeEnum.SaveFile)
            {
                WriteAssemblyDocument(path);
            }
            else
            {
                OpenAssemblyDocument(path);
            }
        };
        page.AddChild(_asmFileDialog);

        _asmDiscardDialog = new ConfirmationDialog
        {
            Name = "DiscardChanges",
            Title = "Unsaved source",
            DialogText = "Discard the edits to this assembly source?",
            OkButtonText = "Discard",
        };
        _asmDiscardDialog.Confirmed += () =>
        {
            Action? replace = _asmReplaceConfirmed;
            _asmReplaceConfirmed = null;
            replace?.Invoke();
        };
        _asmDiscardDialog.Canceled += () => _asmReplaceConfirmed = null;
        page.AddChild(_asmDiscardDialog);

        page.VisibilityChanged += RefreshActAsm;
        ShowAssemblyResult();
        RefreshActAsm();
    }

    private void AddAssemblyExamples(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (string path in Directory.EnumerateFiles(directory, "*.asm").Order(StringComparer.OrdinalIgnoreCase))
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            var known = AvmDemos.All.FirstOrDefault(demo =>
                stem.Equals(demo.Name.Replace(' ', '-'), StringComparison.OrdinalIgnoreCase));
            string caption = known?.Name ?? stem.Replace('-', ' ');
            _asmExamplePaths.Add(path);
            _asmExamples.AddItem(caption);
        }
    }

    private void ReplaceAssemblyDocument(Action replace)
    {
        if (_asmEditor.Text == _asmSavedText)
        {
            replace();
            return;
        }

        _asmReplaceConfirmed = replace;
        _asmDiscardDialog.PopupCentered();
    }

    private void SetAssemblyDocument(string source, string? path = null, bool example = false)
    {
        _asmPath = path;
        _asmSavedText = source.ReplaceLineEndings("\n");
        _asmIsExample = example;
        _asmEditor.Text = _asmSavedText;
        _asmEditor.ClearUndoHistory();
        _asmEditor.SetCaretLine(0);
        _asmEditor.SetCaretColumn(0);
        AssemblyDiagnosticMessage("Assemble the editor source to check it.");
        RefreshActAsm();
    }

    private void ShowAssemblyFileDialog(bool save)
    {
        _asmFileDialog.FileMode = save ? FileDialog.FileModeEnum.SaveFile : FileDialog.FileModeEnum.OpenFile;
        _asmFileDialog.Title = save ? "Save ActASM source" : "Open ActASM source";
        _asmFileDialog.CurrentDir = Path.GetDirectoryName(AssemblyDocumentPath)!;
        _asmFileDialog.CurrentFile = save ? Path.GetFileName(AssemblyDocumentPath) : "";
        _asmFileDialog.PopupCenteredRatio(0.7f);
    }

    private void OpenAssemblyDocument(string path, bool example = false)
    {
        try
        {
            SetAssemblyDocument(File.ReadAllText(path), Path.GetFullPath(path), example);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AssemblyDiagnosticMessage($"Could not open source. {ex.Message}");
        }
    }

    private void SaveAssemblyDocument()
    {
        if (_asmPath is null || _asmIsExample)
        {
            ShowAssemblyFileDialog(save: true);
            return;
        }

        WriteAssemblyDocument(_asmPath);
    }

    private void WriteAssemblyDocument(string path)
    {
        try
        {
            File.WriteAllText(path, _asmEditor.Text);
            _asmPath = Path.GetFullPath(path);
            _asmSavedText = _asmEditor.Text;
            _asmIsExample = false;
            RefreshActAsm();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AssemblyDiagnosticMessage($"Could not save source. {ex.Message}");
        }
    }

    private void AssembleEditor()
    {
        ReleaseParameterFocus();
        string path = AssemblyDocumentPath;
        string source = _asmEditor.Text;
        var result = Assembler.Assemble(path, source, File.ReadAllText);
        _asmBuildFailed = result.Image is null;
        if (result.Image is not { } image)
        {
            AssemblyDiagnosticMessage(string.Join('\n', result.Diagnostics.Select(issue =>
                $"{Path.GetFileName(issue.File)}:{issue.Line}:{issue.Column} {issue.Message}")));
            RefreshActAsm();
            return;
        }

        _asmBuiltImage = image;
        _asmBuiltPath = path;
        _asmBuiltText = source;
        _asmBuildNumber++;
        _asmDiagnostics = "Assembly succeeded.";
        _asmListing = FormatAssemblyListing(image.Debug);
        _asmResultView.Select(1);
        ShowAssemblyResult();
        RefreshActAsm();
    }

    private void LoadAssemblyBuild()
    {
        if (!BuildMatchesEditor || CpuLab is not { } avm || _asmBuiltImage is not { } image)
        {
            return;
        }

        string name = Path.GetFileName(_asmBuiltPath);
        if (!avm.Load(image, name))
        {
            AssemblyDiagnosticMessage($"Program requires {image.RequiredSpan} bytes and did not load.");
            return;
        }

        _asmLoadedBuildImage = image;
        _asmLoadedBuildNumber = _asmBuildNumber;
        PresentLoadedAssembly();
    }

    private void OpenExecutableImage(string path)
    {
        if (CpuLab is not { } avm)
        {
            return;
        }

        try
        {
            if (new FileInfo(path).Length > AvmCpu.AddressSpaceSize + ProgramImageFile.HeaderSize)
            {
                AssemblyDiagnosticMessage("The file is larger than an AVM image.");
                return;
            }

            var image = ProgramImageFile.Decode(File.ReadAllBytes(path));
            if (!avm.Load(image, Path.GetFileName(path)))
            {
                AssemblyDiagnosticMessage($"Program requires {image.RequiredSpan} bytes and did not load.");
                return;
            }

            PresentLoadedAssembly();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AssemblyDiagnosticMessage($"Could not open AVM image. {ex.Message}");
        }
    }

    private void PresentLoadedAssembly()
    {
        _cpuFollow.SetPressedNoSignal(true);
        CpuMessage("");
        ShowAssemblyCpuControls(showSource: true);
    }

    private void ShowAssemblyCpuControls(bool showSource)
    {
        ReleaseParameterFocus();
        _asmTabs.CurrentTab = _cpuPage.GetIndex();
        if (showSource)
        {
            ShowCpuView(4);
        }
    }

    private void RefreshActAsm()
    {
        string filename = _asmPath is null ? "Untitled.asm" : Path.GetFileName(_asmPath);
        string edited = _asmEditor.Text == _asmSavedText ? "" : " • unsaved edits";
        _asmDocument.Text = $"Editor · {filename}{edited}";
        _asmDocument.TooltipText = _asmPath ?? "Relative includes in untitled source resolve from examples/actasm.";
        _asmBuild.Text = _asmBuiltImage is { } image
            ? FormattableString.Invariant($"Build {_asmBuildNumber} · {image.RequiredSpan} B · entry {image.Entry:X4}{(BuildMatchesEditor ? "" : " · earlier build")}")
            : "Build · no successful assembly";
        _asmBuild.TooltipText = _asmBuiltImage is null ? "" : _asmBuiltPath;
        _asmBuild.AddThemeColorOverride("font_color", BuildMatchesEditor ? Teal : Muted);

        var avm = CpuLab;
        string loaded = avm?.LoadedProgramName ?? "none";
        if (avm?.LoadedImage is { } loadedImage && ReferenceEquals(loadedImage, _asmLoadedBuildImage))
        {
            loaded = $"build {_asmLoadedBuildNumber}";
        }
        _asmLoaded.Text = $"CPU · {loaded}";
        _asmLoaded.TooltipText = avm?.LoadedProgramName ?? "";
        _asmLoad.Disabled = !BuildMatchesEditor || avm is null;
    }

    private void AssemblyDiagnosticMessage(string message)
    {
        _asmDiagnostics = message;
        _asmResultView.Select(0);
        ShowAssemblyResult();
    }

    private void ShowAssemblyResult()
    {
        bool listing = _asmResultView.Selected == 1;
        _asmOutput.WrapMode = listing ? TextEdit.LineWrappingMode.None : TextEdit.LineWrappingMode.Boundary;
        _asmOutput.Text = listing
            ? _asmListing.Length > 0 ? _asmListing : "Assemble source to generate a listing."
            : _asmDiagnostics;
        _asmOutput.SetCaretLine(0);
        _asmOutput.SetCaretColumn(0);
    }

    private static string FormatAssemblyListing(DebugMap? debug)
    {
        if (debug is null)
        {
            return "";
        }

        var listing = new StringBuilder();
        string? file = null;
        foreach (var entry in debug.Entries)
        {
            if (entry.File != file)
            {
                file = entry.File;
                listing.AppendLine(Path.GetFileName(file));
            }

            var bytes = entry.OriginalBytes.Span;
            int preview = Math.Min(bytes.Length, 4);
            var words = new StringBuilder();
            for (int index = 0; index < preview; index++)
            {
                if (index > 0)
                {
                    words.Append(' ');
                }
                words.Append(bytes[index].ToString("X2", CultureInfo.InvariantCulture));
            }
            if (preview < bytes.Length)
            {
                words.Append('…');
            }
            listing.AppendLine(FormattableString.Invariant($"{entry.Address:X4}  {words,-12} {entry.Line,4}  {entry.Text.Trim()}"));
        }
        return listing.ToString().TrimEnd();
    }

    private Control BuildCpuSource(VBoxContainer page)
    {
        var contents = new VBoxContainer { Name = "Source" };
        page.AddChild(contents);
        _cpuSourceStatus = AddCpuLabel(contents, "Status", 13, Muted);
        _cpuSourceStatus.MouseFilter = MouseFilterEnum.Pass;
        _cpuOriginalSource = MakeAssemblyCodeEdit("Original", 145, editable: false);
        contents.AddChild(_cpuOriginalSource);
        return contents;
    }

    private void RefreshCpuSource(AvmLaboratory avm, AvmDecodedInstruction decoded)
    {
        var debug = avm.LoadedDebug;
        _cpuSourceStatus.TooltipText = "";
        var cpu = avm.Cpu;
        if (debug is null)
        {
            SetCpuOriginalSource(null, null);
            _cpuSourceStatus.Text = "No source map for the loaded program.";
            _cpuSourceStatus.AddThemeColorOverride("font_color", Muted);
            return;
        }

        var entry = debug.FindAt(cpu.PC);
        SetCpuOriginalSource(debug, entry);
        _cpuSourceStatus.TooltipText = entry?.File ?? "";
        bool originalStart = entry is { IsInstruction: true } && entry.Address == cpu.PC;
        int length = originalStart ? entry!.Length : decoded.Valid ? decoded.Length : 1;
        bool changed = LiveBytesDifferFromImage(avm, length);
        string location = entry is null ? "" : FormattableString.Invariant(
            $"{Path.GetFileName(entry.File)}:{entry.Line}:{entry.Column} · original source\n");
        string relationship = entry switch
        {
            { IsInstruction: true } when originalStart =>
                changed ? "Live bytes changed since assembly." : "Original instruction matches live RAM.",
            { IsInstruction: true } =>
                FormattableString.Invariant($"PC is inside an original instruction operand (+{cpu.PC - entry.Address})."),
            not null => "PC is in original data.",
            _ => "No original source at this address.",
        };
        if (changed && !originalStart)
        {
            relationship += " Live bytes changed since assembly.";
        }
        _cpuSourceStatus.Text = location + relationship;
        _cpuSourceStatus.AddThemeColorOverride("font_color", originalStart && !changed ? Teal : Amber);
    }

    private static bool LiveBytesDifferFromImage(AvmLaboratory avm, int length)
    {
        if (avm.LoadedImage is not { } image)
        {
            return false;
        }

        var cpu = avm.Cpu;
        var original = image.Memory.Span;
        int end = Math.Min(cpu.PC + length, cpu.MemorySize);
        for (int address = cpu.PC; address < end; address++)
        {
            byte initial = address < original.Length ? original[address] : (byte)0;
            if (cpu.ReadMemory(address) != initial)
            {
                return true;
            }
        }
        return false;
    }

    private void SetCpuOriginalSource(DebugMap? debug, ListingEntry? entry)
    {
        string? file = entry?.File;
        if (!ReferenceEquals(_shownSourceMap, debug) || _shownSourceFile != file)
        {
            _shownSourceMap = debug;
            _shownSourceFile = file;
            _cpuOriginalSource.Text = debug?.Files.FirstOrDefault(source => source.Path == file)?.Text
                ?? entry?.Text ?? "";
            _highlightedSourceLine = -1;
        }

        int line = (entry?.Line ?? 0) - 1;
        if (line == _highlightedSourceLine || line >= _cpuOriginalSource.GetLineCount())
        {
            return;
        }

        if (_highlightedSourceLine >= 0)
        {
            _cpuOriginalSource.SetLineBackgroundColor(_highlightedSourceLine, Colors.Transparent);
        }
        _highlightedSourceLine = line;
        if (line >= 0)
        {
            _cpuOriginalSource.SetLineBackgroundColor(line, new Color("#284e4b"));
            _cpuOriginalSource.SetCaretLine(line);
            _cpuOriginalSource.SetCaretColumn(0);
            _cpuOriginalSource.CenterViewportToCaret();
        }
    }

    private static Label ActAsmStatusLabel(Node parent, string name, Color color)
    {
        var label = AddCpuLabel(parent, name, 13, color);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.MouseFilter = MouseFilterEnum.Pass;
        return label;
    }

    private static CodeEdit MakeAssemblyCodeEdit(string name, float height, bool editable)
    {
        var code = new CodeEdit
        {
            Name = name,
            CustomMinimumSize = new Vector2(0, height),
            Editable = editable,
            GuttersDrawLineNumbers = true,
            CaretBlink = editable,
            FocusMode = editable ? FocusModeEnum.All : FocusModeEnum.None,
            IndentUseSpaces = true,
        };
        StyleAssemblyText(code);
        code.AddThemeColorOverride("line_number_color", Muted);
        var syntax = new CodeHighlighter
        {
            NumberColor = new Color("#e8bf83"),
            SymbolColor = Muted,
            MemberVariableColor = Ink,
            FunctionColor = Ink,
        };
        syntax.AddColorRegion(";", "", new Color("#8ba1b7"), lineOnly: true);
        syntax.AddColorRegion("\"", "\"", new Color("#e8bf83"), lineOnly: true);
        foreach (var instruction in AvmInstructionSet.Definitions)
        {
            syntax.AddKeywordColor(instruction.Name, Teal);
            syntax.AddKeywordColor(instruction.Name.ToLowerInvariant(), Teal);
        }
        for (int register = 0; register < AvmCpu.RegisterCount; register++)
        {
            syntax.AddKeywordColor($"R{register}", new Color("#b5c7f5"));
            syntax.AddKeywordColor($"r{register}", new Color("#b5c7f5"));
        }
        code.SyntaxHighlighter = syntax;
        return code;
    }

    private static void StyleAssemblyText(TextEdit editor)
    {
        editor.AddThemeStyleboxOverride("normal", Box(new Color("#0c1723"), Border, 6, 4));
        editor.AddThemeStyleboxOverride("read_only", Box(new Color("#0c1723"), Border, 6, 4));
        editor.AddThemeStyleboxOverride("focus", Box(new Color("#111e2c"), Teal, 5, 3));
        editor.AddThemeFontOverride("font", CpuMonospace);
        editor.AddThemeColorOverride("font_color", Ink);
        editor.AddThemeColorOverride("font_readonly_color", Ink);
        editor.AddThemeFontSizeOverride("font_size", 13);
    }
}

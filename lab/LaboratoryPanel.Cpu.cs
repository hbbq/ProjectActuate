using Godot;
using ProjectActuate.Avm;
using System;
using System.Globalization;
using System.Text;

namespace ProjectActuate;

public partial class LaboratoryPanel
{
    private const int CpuPageBytes = 64;
    private static readonly SystemFont CpuMonospace = new()
    {
        FontNames = ["Consolas", "DejaVu Sans Mono"],
    };

    private AvmLaboratory? _avm;
    private Control _cpuPage = null!;
    private readonly Control[] _cpuViews = new Control[4];
    private readonly LineEdit[] _cpuRegisterFields = new LineEdit[10];
    private Button _cpuRun = null!;
    private Button _cpuPause = null!;
    private Button _cpuStep = null!;
    private Button _cpuMemoryWrite = null!;
    private SpinBox _cpuClock = null!;
    private Label _cpuState = null!;
    private Label _cpuFlags = null!;
    private Label _cpuCounters = null!;
    private Label _cpuDecode = null!;
    private Label _cpuMessage = null!;
    private Label _cpuDemoDescription = null!;
    private OptionButton _cpuView = null!;
    private OptionButton _cpuDemo = null!;
    private TextEdit _cpuHex = null!;
    private LineEdit _cpuInspectAddress = null!;
    private LineEdit _cpuMemoryByte = null!;
    private CheckButton _cpuFollow = null!;
    private RichTextLabel _cpuDump = null!;
    private Label _cpuTrace = null!;
    private int _cpuPageAddress;

    private void BuildCpuPage(TabContainer tabs)
    {
        var page = new VBoxContainer { Name = "CPU" };
        page.AddThemeConstantOverride("separation", 6);
        tabs.AddChild(page);
        _cpuPage = page;

        _cpuState = AddCpuLabel(page, "State", 15, Teal);
        _cpuFlags = AddCpuLabel(page, "Flags", 13, Muted);
        _cpuCounters = AddCpuLabel(page, "Counters", 13, Muted);
        _cpuDecode = AddCpuLabel(page, "Decode", 13, Ink);
        _cpuDecode.AddThemeFontOverride("font", CpuMonospace);

        var actions = new HBoxContainer { Name = "Actions" };
        actions.AddThemeConstantOverride("separation", 5);
        page.AddChild(actions);
        _cpuRun = MakeButton("Run", "Run", true);
        _cpuRun.Pressed += () =>
        {
            ReleaseParameterFocus();
            if (_avm is { } avm && !avm.Run())
            {
                CpuMessage("Reset or load bytecode to run again.", true);
            }
            else
            {
                CpuMessage("");
            }
            RefreshCpu();
        };
        actions.AddChild(_cpuRun);

        _cpuPause = MakeButton("Pause", "Pause", false);
        _cpuPause.Pressed += () =>
        {
            ReleaseParameterFocus();
            _avm?.Pause();
            CpuMessage("CPU paused. Robot physics continues.");
            RefreshCpu();
        };
        actions.AddChild(_cpuPause);

        _cpuStep = MakeButton("Step", "Step", false);
        _cpuStep.Pressed += () =>
        {
            ReleaseParameterFocus();
            if (_avm is { } avm)
            {
                avm.Step();
            }
            CpuMessage("");
            RefreshCpu();
        };
        actions.AddChild(_cpuStep);

        var reset = MakeButton("Reset", "Reset", false);
        reset.TooltipText = "Reset the processor state and retain the current RAM contents.";
        reset.Pressed += () =>
        {
            ReleaseParameterFocus();
            _avm?.Reset();
            CpuMessage("Processor reset. RAM retained.");
            RefreshCpu();
        };
        actions.AddChild(reset);

        var clock = MakeGrid("Clock", 2);
        var clockCaption = Text("Clock · cycles/s", 13, Muted);
        clockCaption.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        clock.AddChild(clockCaption);
        _cpuClock = MakeNumberField("Rate", 60, 60000, 1, 1200, 100f);
        _cpuClock.ValueChanged += value =>
        {
            if (_avm is { } avm && double.IsFinite(value))
            {
                avm.CyclesPerSecond = (int)value;
            }
        };
        clock.AddChild(_cpuClock);
        page.AddChild(clock);
        AddDivider(page);

        _cpuView = new OptionButton { Name = "View", FocusMode = FocusModeEnum.None };
        _cpuView.AddThemeFontSizeOverride("font_size", 14);
        foreach (string view in new[] { "Program", "Registers", "Memory", "External calls" })
        {
            _cpuView.AddItem(view);
        }
        page.AddChild(_cpuView);
        _cpuViews[0] = BuildCpuProgram(page);
        _cpuViews[1] = BuildCpuRegisters(page);
        _cpuViews[2] = BuildCpuMemory(page);
        _cpuViews[3] = BuildCpuCalls(page);
        _cpuMessage = AddCpuLabel(page, "Message", 13, Muted);
        _cpuMessage.Visible = false;

        _cpuView.ItemSelected += index =>
        {
            ReleaseParameterFocus();
            ShowCpuView((int)index);
        };
        page.VisibilityChanged += RefreshCpu;
        ShowCpuView(0);
    }

    private Control BuildCpuProgram(VBoxContainer page)
    {
        var contents = new VBoxContainer { Name = "Program" };
        contents.AddThemeConstantOverride("separation", 7);
        page.AddChild(contents);

        _cpuDemo = new OptionButton { Name = "Demo", FocusMode = FocusModeEnum.None };
        _cpuDemo.AddThemeFontSizeOverride("font_size", 14);
        foreach (var demo in AvmDemos.All)
        {
            _cpuDemo.AddItem(demo.Name);
        }
        contents.AddChild(_cpuDemo);
        if (AvmDemos.All.Count > 0)
        {
            _cpuDemo.Select(0);
        }

        _cpuDemoDescription = AddCpuLabel(contents, "DemoDescription", 13, Muted);
        _cpuDemo.ItemSelected += _ => ShowCpuDemoDescription();
        ShowCpuDemoDescription();

        var loadDemo = MakeButton("LoadDemo", "Load demo", false);
        loadDemo.Disabled = AvmDemos.All.Count == 0;
        loadDemo.Pressed += () =>
        {
            if (_cpuDemo.Selected >= 0)
            {
                LoadCpuHex(AvmDemos.All[_cpuDemo.Selected].Hex, copyToEditor: true);
            }
        };
        contents.AddChild(loadDemo);

        contents.AddChild(Text("Raw bytecode", 14, Teal));
        _cpuHex = new TextEdit
        {
            Name = "Hex",
            PlaceholderText = "00 01",
            CustomMinimumSize = new Vector2(0, 112),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _cpuHex.AddThemeStyleboxOverride("normal", Box(new Color("#0c1723"), Border, 6, 4));
        _cpuHex.AddThemeStyleboxOverride("focus", Box(new Color("#111e2c"), Teal, 6, 4));
        _cpuHex.AddThemeFontOverride("font", CpuMonospace);
        _cpuHex.AddThemeFontSizeOverride("font_size", 13);
        contents.AddChild(_cpuHex);

        var loadHex = MakeButton("LoadHex", "Load hex", true);
        loadHex.Pressed += () => LoadCpuHex(_cpuHex.Text, copyToEditor: false);
        contents.AddChild(loadHex);
        return contents;
    }

    private Control BuildCpuRegisters(VBoxContainer page)
    {
        var contents = new VBoxContainer { Name = "Registers" };
        contents.AddThemeConstantOverride("separation", 8);
        page.AddChild(contents);
        var values = MakeGrid("Values", 4);
        contents.AddChild(values);
        for (int index = 0; index < _cpuRegisterFields.Length; index++)
        {
            int register = index;
            string name = register < 8 ? $"R{register}" : register == 8 ? "PC" : "SP";
            values.AddChild(Text(name, 13, Muted));
            var field = MakeCpuHexField(name, 76f, 6);
            field.TextSubmitted += value => ApplyCpuRegister(register, value);
            _cpuRegisterFields[register] = field;
            values.AddChild(field);
        }

        AddCpuLabel(contents, "Help", 13, Muted).Text = "While paused, enter a hex value and press Enter to write it.";
        return contents;
    }

    private Control BuildCpuMemory(VBoxContainer page)
    {
        var contents = new VBoxContainer { Name = "Memory" };
        contents.AddThemeConstantOverride("separation", 6);
        page.AddChild(contents);

        _cpuFollow = new CheckButton { Name = "FollowPC", Text = "Follow PC", ButtonPressed = true, FocusMode = FocusModeEnum.None };
        _cpuFollow.AddThemeFontSizeOverride("font_size", 13);
        _cpuFollow.Toggled += following =>
        {
            if (!following && _avm is { } avm)
            {
                _cpuPageAddress = Math.Min(avm.Cpu.PC, avm.Cpu.MemorySize - 1);
                _cpuInspectAddress.Text = _cpuPageAddress.ToString("X4", CultureInfo.InvariantCulture);
            }
            RefreshCpu();
        };
        contents.AddChild(_cpuFollow);

        var nav = new HBoxContainer { Name = "Nav" };
        nav.AddThemeConstantOverride("separation", 5);
        contents.AddChild(nav);
        var previous = MakeButton("Previous", "−64", false);
        previous.Pressed += () => BrowseCpuMemory(-CpuPageBytes);
        nav.AddChild(previous);

        _cpuInspectAddress = MakeCpuHexField("Address", 70f, 6);
        _cpuInspectAddress.TooltipText = "Hex address to inspect or edit.";
        _cpuInspectAddress.TextSubmitted += _ => ShowCpuMemoryAddress();
        nav.AddChild(_cpuInspectAddress);
        var go = MakeButton("Go", "Go", false);
        go.Pressed += ShowCpuMemoryAddress;
        nav.AddChild(go);
        var next = MakeButton("Next", "+64", false);
        next.Pressed += () => BrowseCpuMemory(CpuPageBytes);
        nav.AddChild(next);

        _cpuDump = new RichTextLabel
        {
            Name = "Dump",
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            SelectionEnabled = false,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(0, 165),
        };
        _cpuDump.AddThemeColorOverride("default_color", Ink);
        _cpuDump.AddThemeFontOverride("normal_font", CpuMonospace);
        _cpuDump.AddThemeFontSizeOverride("normal_font_size", 13);
        contents.AddChild(_cpuDump);

        var edit = new HBoxContainer { Name = "Edit" };
        edit.AddThemeConstantOverride("separation", 5);
        edit.AddChild(Text("Byte", 13, Muted));
        _cpuMemoryByte = MakeCpuHexField("Byte", 63f, 4);
        _cpuMemoryByte.TooltipText = "Single hex byte to write at the address above.";
        edit.AddChild(_cpuMemoryByte);
        _cpuMemoryWrite = MakeButton("Write", "Write byte", false);
        _cpuMemoryWrite.Pressed += WriteCpuMemoryByte;
        edit.AddChild(_cpuMemoryWrite);
        contents.AddChild(edit);
        return contents;
    }

    private Control BuildCpuCalls(VBoxContainer page)
    {
        var contents = new VBoxContainer { Name = "Calls" };
        page.AddChild(contents);
        var scroll = new ScrollContainer
        {
            Name = "Scroll",
            CustomMinimumSize = new Vector2(0, 368),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FocusMode = FocusModeEnum.None,
        };
        scroll.GetVScrollBar().FocusMode = FocusModeEnum.None;
        contents.AddChild(scroll);
        _cpuTrace = AddCpuLabel(scroll, "Trace", 13, Ink);
        _cpuTrace.AddThemeFontOverride("font", CpuMonospace);
        _cpuTrace.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return contents;
    }

    public void InitializeCpu(AvmLaboratory avm)
    {
        _avm = avm;
        _cpuClock.SetValueNoSignal(avm.CyclesPerSecond);
        _cpuFollow.Text = FormattableString.Invariant($"Follow PC · {avm.Cpu.MemorySize} B RAM");
        RefreshCpu();
    }

    public void RefreshCpu()
    {
        if (_avm is not { } avm || !_cpuPage.IsVisibleInTree())
        {
            return;
        }

        var cpu = avm.Cpu;
        if (cpu.Fault is { } fault)
        {
            _cpuState.Text = $"Faulted · {fault.Code} at {fault.PC:X4}\n{fault.Message}";
            _cpuState.AddThemeColorOverride("font_color", Amber);
        }
        else
        {
            _cpuState.Text = $"{cpu.Status} · PC {cpu.PC:X4} · SP {cpu.SP:X4}";
            _cpuState.AddThemeColorOverride("font_color", Teal);
        }
        _cpuFlags.Text = $"Flags · {FormatCpuFlag(cpu.Flags, AvmFlags.Zero, 'Z')} " +
            $"{FormatCpuFlag(cpu.Flags, AvmFlags.Carry, 'C')} " +
            $"{FormatCpuFlag(cpu.Flags, AvmFlags.Negative, 'N')} " +
            $"{FormatCpuFlag(cpu.Flags, AvmFlags.Overflow, 'V')}";
        _cpuCounters.Text = FormattableString.Invariant($"Instructions {cpu.Instructions} · cycles {cpu.Cycles}");
        var decoded = cpu.Decode(cpu.PC);
        _cpuDecode.Text = decoded.Valid
            ? FormattableString.Invariant($"{decoded.Text} · {decoded.Length} B / {decoded.Cycles} c")
            : decoded.Text;
        bool paused = cpu.Status == AvmStatus.Paused;
        _cpuRun.Disabled = !paused;
        _cpuStep.Disabled = !paused;
        _cpuPause.Disabled = cpu.Status != AvmStatus.Running;

        switch (_cpuView.Selected)
        {
            case 1:
                RefreshCpuRegisters(cpu, paused);
                break;
            case 2:
                RefreshCpuMemory(cpu, paused);
                break;
            case 3:
                RefreshCpuTrace(avm);
                break;
        }
    }

    private void RefreshCpuRegisters(AvmCpu cpu, bool paused)
    {
        for (int index = 0; index < _cpuRegisterFields.Length; index++)
        {
            var field = _cpuRegisterFields[index];
            field.Editable = paused;
            if (!field.HasFocus())
            {
                ushort value = index < 8 ? cpu.GetRegister(index) : index == 8 ? cpu.PC : cpu.SP;
                field.Text = value.ToString("X4", CultureInfo.InvariantCulture);
            }
        }
    }

    private void RefreshCpuMemory(AvmCpu cpu, bool paused)
    {
        _cpuMemoryByte.Editable = paused;
        _cpuMemoryWrite.Disabled = !paused;

        int anchor = _cpuFollow.ButtonPressed ? cpu.PC : _cpuPageAddress;
        int bounded = Math.Clamp(anchor, 0, cpu.MemorySize - 1);
        int page = bounded / CpuPageBytes * CpuPageBytes;
        if (_cpuFollow.ButtonPressed && !_cpuInspectAddress.HasFocus())
        {
            _cpuInspectAddress.Text = bounded.ToString("X4", CultureInfo.InvariantCulture);
        }

        var dump = new StringBuilder(600);
        int end = Math.Min(page + CpuPageBytes, cpu.MemorySize);
        for (int address = page; address < end; address++)
        {
            if ((address - page) % 8 == 0)
            {
                if (address != page)
                {
                    dump.Append('\n');
                }
                dump.Append($"{address:X4}  ");
            }
            bool current = address == cpu.PC;
            if (current)
            {
                dump.Append("[bgcolor=#306759][color=#ffffff]");
            }
            dump.Append(cpu.ReadMemory(address).ToString("X2", CultureInfo.InvariantCulture));
            if (current)
            {
                dump.Append("[/color][/bgcolor]");
            }
            dump.Append(' ');
        }

        string bytes = dump.ToString();
        if (_cpuDump.Text != bytes)
        {
            _cpuDump.Text = bytes;
        }
    }

    private void RefreshCpuTrace(AvmLaboratory avm)
    {
        var entries = avm.RecentCalls;
        if (entries.Count == 0)
        {
            _cpuTrace.Text = "No peripheral or system calls yet.";
            return;
        }
        var trace = new StringBuilder();
        for (int index = entries.Count - 1; index >= 0; index--)
        {
            trace.AppendLine(entries[index]);
        }
        _cpuTrace.Text = trace.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    private void ShowCpuView(int selected)
    {
        _cpuView.Select(selected);
        for (int index = 0; index < _cpuViews.Length; index++)
        {
            _cpuViews[index].Visible = index == selected;
        }
        RefreshCpu();
    }

    private void ShowCpuDemoDescription()
    {
        _cpuDemoDescription.Text = _cpuDemo.Selected >= 0 ? AvmDemos.All[_cpuDemo.Selected].Description : "";
        _cpuDemoDescription.Visible = _cpuDemoDescription.Text.Length > 0;
    }

    private void LoadCpuHex(string text, bool copyToEditor)
    {
        ReleaseParameterFocus();
        if (_avm is not { } avm)
        {
            return;
        }
        if (!AvmDemos.TryParseHex(text, out var bytes) || bytes.Length == 0)
        {
            CpuMessage("Enter complete hexadecimal bytes.", true);
            return;
        }
        if (!avm.Load(bytes))
        {
            CpuMessage("Bytecode does not fit the installed RAM.", true);
            return;
        }
        if (copyToEditor)
        {
            _cpuHex.Text = text;
        }
        _cpuFollow.SetPressedNoSignal(true);
        CpuMessage(FormattableString.Invariant($"Loaded {bytes.Length} bytes into RAM."));
        RefreshCpu();
    }

    private void ApplyCpuRegister(int register, string input)
    {
        if (_avm is not { } avm)
        {
            return;
        }
        _cpuRegisterFields[register].ReleaseFocus();
        if (!TryParseCpuHex(input, out ushort value))
        {
            CpuMessage("Enter a hexadecimal word from 0000 to FFFF.", true);
        }
        else
        {
            bool written = register switch
            {
                < 8 => avm.Cpu.TrySetRegister(register, value),
                8 => avm.Cpu.TrySetPC(value),
                _ => avm.Cpu.TrySetSP(value),
            };
            string message = written ? "Register written." : avm.Cpu.Status != AvmStatus.Paused
                ? "Pause the CPU before writing registers."
                : register == 8 ? "PC must address installed RAM." : "SP must be even and within stack bounds.";
            CpuMessage(message, !written);
        }
        RefreshCpu();
    }

    private void ShowCpuMemoryAddress()
    {
        ReleaseParameterFocus();
        if (_avm is { } avm && TryParseCpuHex(_cpuInspectAddress.Text, out ushort address) &&
            address < avm.Cpu.MemorySize)
        {
            _cpuFollow.SetPressedNoSignal(false);
            _cpuPageAddress = address;
            CpuMessage("");
            RefreshCpu();
        }
        else
        {
            CpuMessage("Enter a hexadecimal address in installed RAM.", true);
        }
    }

    private void BrowseCpuMemory(int delta)
    {
        ReleaseParameterFocus();
        if (_avm is not { } avm)
        {
            return;
        }
        int current = _cpuFollow.ButtonPressed ? avm.Cpu.PC : _cpuPageAddress;
        int page = current / CpuPageBytes * CpuPageBytes;
        int lastPage = (avm.Cpu.MemorySize - 1) / CpuPageBytes * CpuPageBytes;
        _cpuPageAddress = Math.Clamp(page + delta, 0, lastPage);
        _cpuFollow.SetPressedNoSignal(false);
        _cpuInspectAddress.Text = _cpuPageAddress.ToString("X4", CultureInfo.InvariantCulture);
        CpuMessage("");
        RefreshCpu();
    }

    private void WriteCpuMemoryByte()
    {
        ReleaseParameterFocus();
        if (_avm is not { } avm)
        {
            return;
        }
        if (!TryParseCpuHex(_cpuInspectAddress.Text, out ushort address) || address >= avm.Cpu.MemorySize ||
            !TryParseCpuHex(_cpuMemoryByte.Text, out ushort value) || value > byte.MaxValue)
        {
            CpuMessage("Enter a valid RAM address and a hex byte from 00 to FF.", true);
            return;
        }
        if (!avm.Cpu.TryWriteMemory(address, (byte)value))
        {
            CpuMessage("Pause the CPU before writing RAM.", true);
            return;
        }
        _cpuPageAddress = address;
        _cpuFollow.SetPressedNoSignal(false);
        CpuMessage(FormattableString.Invariant($"Wrote {value:X2} at {address:X4}."));
        RefreshCpu();
    }

    private void CpuMessage(string message, bool error = false)
    {
        _cpuMessage.Text = message;
        _cpuMessage.Visible = message.Length > 0;
        _cpuMessage.AddThemeColorOverride("font_color", error ? Amber : Muted);
    }

    private static Label AddCpuLabel(Node parent, string name, int size, Color color)
    {
        var label = Text("", size, color);
        label.Name = name;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        parent.AddChild(label);
        return label;
    }

    private static LineEdit MakeCpuHexField(string name, float width, int length)
    {
        var field = new LineEdit
        {
            Name = name,
            Text = length == 4 ? "00" : "0000",
            MaxLength = length,
            Alignment = HorizontalAlignment.Center,
            CustomMinimumSize = new Vector2(width, 28),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SelectAllOnFocus = true,
        };
        field.AddThemeFontOverride("font", CpuMonospace);
        field.AddThemeFontSizeOverride("font_size", 13);
        field.AddThemeStyleboxOverride("normal", Box(new Color("#0c1723"), Border, 5, 3));
        field.AddThemeStyleboxOverride("focus", Box(new Color("#111e2c"), Teal, 5, 3));
        return field;
    }

    private static bool TryParseCpuHex(string value, out ushort result)
    {
        ReadOnlySpan<char> digits = value.AsSpan().Trim();
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            digits = digits[2..];
        }
        return ushort.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out result);
    }

    private static string FormatCpuFlag(AvmFlags flags, AvmFlags bit, char label) =>
        $"{label}{((flags & bit) != 0 ? 1 : 0)}";
}

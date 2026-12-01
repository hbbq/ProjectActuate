using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProjectActuate;

public partial class LaboratoryPanel : PanelContainer
{
    private static readonly Color Ink = new("#e5f0f7");
    private static readonly Color Muted = new("#a5bacd");
    private static readonly Color Teal = new("#82e9da");
    private static readonly Color Border = new("#2c4357");
    private static readonly Color Amber = new("#ffc47c");

    private readonly List<SpinBox> _fields = [];
    private readonly record struct WheelReading(Label Left, Label Right)
    {
        public void SetValues(string left, string right)
        {
            Left.Text = left;
            Right.Text = right;
        }
    }

    private WheelReading _power;
    private WheelReading _speed;
    private WheelReading _rotation;
    private WheelReading _load;
    private WheelReading _slip;
    private WheelReading _condition;
    private DriveParameters _appliedParameters = DriveParameters.Default;
    private Label _settingsStatus = null!;
    private SpinBox _motorSpeed = null!;
    private SpinBox _motorTorque = null!;
    private SpinBox _mass = null!;
    private SpinBox _wheelDiameter = null!;
    private SpinBox _wheelSpacing = null!;
    private SpinBox _longitudinalTraction = null!;
    private SpinBox _lateralTraction = null!;
    private SpinBox _rollingResistance = null!;
    private Label _velocity = null!;
    private Label _yaw = null!;
    private Label _displacement = null!;
    private Label _distance = null!;

    public event Action<DriveParameters>? ApplyRequested;

    public DriveParameters PendingParameters => new()
    {
        MotorSpeed = (float)_motorSpeed.Value,
        MotorTorque = (float)_motorTorque.Value,
        Mass = (float)_mass.Value,
        WheelDiameter = (float)_wheelDiameter.Value,
        WheelSpacing = (float)_wheelSpacing.Value,
        LongitudinalTraction = (float)_longitudinalTraction.Value,
        LateralTraction = (float)_lateralTraction.Value,
        RollingResistance = (float)_rollingResistance.Value,
    };

    public bool IsEditingParameter => GetFocusedLabEditor() is not null;

    private Control? GetFocusedLabEditor()
    {
        var control = GetViewport().GuiGetFocusOwner();
        return control is (LineEdit or TextEdit) && IsAncestorOf(control) ? control : null;
    }

    public override void _Ready()
    {
        AnchorLeft = 1f;
        AnchorRight = 1f;
        OffsetLeft = -332f;
        OffsetRight = -16f;
        OffsetTop = 16f;
        OffsetBottom = 16f;
        GrowHorizontal = GrowDirection.Begin;

        AddThemeStyleboxOverride("panel", Box(new Color("#142131"), Border, 14f, 14f));
        var layout = new VBoxContainer { Name = "Layout" };
        layout.AddThemeConstantOverride("separation", 6);
        AddChild(layout);
        layout.AddChild(Text("Robot laboratory", 23, Ink));

        var tabs = new TabContainer { Name = "Tabs" };
        tabs.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        tabs.AddThemeStyleboxOverride("tab_selected", Box(new Color("#215548"), new Color("#428f7c"), 2f, 4f));
        tabs.AddThemeStyleboxOverride("tab_unselected", Box(new Color("#1b2c3c"), Border, 2f, 4f));
        tabs.AddThemeStyleboxOverride("tab_hovered", Box(new Color("#263b4e"), Border, 2f, 4f));
        tabs.AddThemeColorOverride("font_selected_color", Ink);
        tabs.AddThemeColorOverride("font_unselected_color", Muted);
        tabs.AddThemeFontSizeOverride("font_size", 12);
        tabs.GetTabBar().FocusMode = FocusModeEnum.None;
        layout.AddChild(tabs);
        tabs.TabChanged += _ => ReleaseParameterFocus();

        var contents = new VBoxContainer { Name = "Drive" };
        contents.AddThemeConstantOverride("separation", 3);
        tabs.AddChild(contents);
        BuildDrivePage(contents);
        BuildSensorPage(tabs);
        BuildFirmwarePage(tabs);
        BuildContractPage(tabs);
        BuildCpuPage(tabs);
        BuildActAsmPage(tabs);
    }

    private void BuildDrivePage(VBoxContainer contents)
    {
        contents.AddChild(Text("Drive settings", 15, Teal));

        var settings = MakeGrid("Parameters", 2);
        contents.AddChild(settings);
        var defaults = DriveParameters.Default;
        _motorSpeed = AddField(settings, "MotorSpeed", "Motor speed · rad/s", 2, 60, 0.1, defaults.MotorSpeed);
        _motorTorque = AddField(settings, "MotorTorque", "Motor torque · N·m", 0.1, 12, 0.05, defaults.MotorTorque);
        _mass = AddField(settings, "RobotMass", "Chassis mass · kg", 0.5, 15, 0.1, defaults.Mass);
        _wheelDiameter = AddField(settings, "WheelDiameter", "Wheel diameter · m", 0.16, 0.55, 0.01, defaults.WheelDiameter);
        _wheelSpacing = AddField(settings, "WheelSpacing", "Wheel spacing · m", 0.78, 1.12, 0.01, defaults.WheelSpacing);
        _longitudinalTraction = AddField(settings, "LongitudinalTraction", "Longitudinal traction", 0, 2, 0.01, defaults.LongitudinalTraction);
        _lateralTraction = AddField(settings, "LateralTraction", "Lateral traction", 0, 2, 0.01, defaults.LateralTraction);
        _rollingResistance = AddField(settings, "RollingResistance", "Rolling resistance", 0, 0.2, 0.001, defaults.RollingResistance);

        _motorSpeed.TooltipText = "No-load speed at full power, shared by both motors.";
        _motorTorque.TooltipText = "Peak shaft torque at full power, shared by both motors.";
        _wheelSpacing.TooltipText = "Distance between the left and right wheel contact points.";
        _longitudinalTraction.TooltipText = "Grip along each wheel's direction of travel.";
        _lateralTraction.TooltipText = "Grip across each wheel's direction of travel.";
        _rollingResistance.TooltipText = "Resistance to motion along the wheel direction.";

        var actions = new HBoxContainer { Name = "Actions" };
        actions.AddThemeConstantOverride("separation", 8);
        var apply = MakeButton("ApplyAndReset", "Apply & reset", true);
        var restore = MakeButton("RestoreDefaults", "Restore defaults", false);
        apply.TooltipText = "Apply staged settings and return all bodies and motors to their initial state.";
        restore.TooltipText = "Restore the original settings and reset the simulation.";
        apply.Pressed += ApplySettings;
        restore.Pressed += RestoreDefaults;
        actions.AddChild(apply);
        actions.AddChild(restore);
        contents.AddChild(actions);

        _settingsStatus = Text("", 13, Muted);
        _settingsStatus.Name = "SettingsStatus";
        contents.AddChild(_settingsStatus);
        foreach (var field in _fields)
        {
            field.ValueChanged += _ => RefreshStatus();
        }
        RefreshStatus();

        AddDivider(contents);
        contents.AddChild(Text("Virtual motor state", 15, Teal));
        var motorReadings = MakeGrid("MotorTelemetry", 3);
        contents.AddChild(motorReadings);
        AddWheelHeaders(motorReadings);
        _power = AddWheelReading(motorReadings, "Power command");
        _speed = AddWheelReading(motorReadings, "Speed · rad/s");
        _rotation = AddWheelReading(motorReadings, "Shaft rotation · rad");

        contents.AddChild(Text("Wheel diagnostics", 15, Teal));
        var wheelReadings = MakeGrid("WheelDiagnostics", 3);
        contents.AddChild(wheelReadings);
        _load = AddWheelReading(wheelReadings, "Load · N·m");
        _slip = AddWheelReading(wheelReadings, "Slip speed · m/s");
        _condition = AddWheelReading(wheelReadings, "Condition");

        AddDivider(contents);
        contents.AddChild(Text("Chassis ground truth", 15, Teal));
        var chassisReadings = MakeGrid("GroundTruthTelemetry", 2);
        contents.AddChild(chassisReadings);
        _velocity = AddChassisReading(chassisReadings, "Velocity X/Y/Z · m/s", "Velocity");
        _yaw = AddChassisReading(chassisReadings, "Yaw rate · rad/s", "Yaw");
        _displacement = AddChassisReading(chassisReadings, "Displacement · m", "Displacement");
        _distance = AddChassisReading(chassisReadings, "Distance traveled · m", "Distance");
    }

    public void ReleaseParameterFocus()
    {
        GetFocusedLabEditor()?.ReleaseFocus();
    }

    public void UpdateTelemetry(
        MotorState left, MotorState right, WheelDiagnostics leftDiagnostics, WheelDiagnostics rightDiagnostics,
        Vector3 chassisVelocity, float yawRate, float displacement, float distance)
    {
        _power.SetValues(FormatPower(left.Command), FormatPower(right.Command));
        _speed.SetValues(Format(left.AngularVelocity), Format(right.AngularVelocity));
        _rotation.SetValues(Format(left.ShaftRotation), Format(right.ShaftRotation));
        _load.SetValues(Format(leftDiagnostics.LoadTorque), Format(rightDiagnostics.LoadTorque));
        _slip.SetValues(Format(leftDiagnostics.SlipSpeed), Format(rightDiagnostics.SlipSpeed));
        UpdateWheelCondition(_condition.Left, leftDiagnostics);
        UpdateWheelCondition(_condition.Right, rightDiagnostics);
        _velocity.Text = FormattableString.Invariant($"({chassisVelocity.X:F2}, {chassisVelocity.Y:F2}, {chassisVelocity.Z:F2})");
        _yaw.Text = Format(yawRate);
        _displacement.Text = Format(displacement);
        _distance.Text = Format(distance);
        _sensorMotorPower.Text = $"{FormatPower(left.Command)} / {FormatPower(right.Command)}";
        _sensorChassisYaw.Text = Format(yawRate);
        _sensorChassisDisplacement.Text = Format(displacement);
    }

    private void ApplySettings()
    {
        // Commit the active field even when Apply is clicked before Enter.
        var focused = GetViewport().GuiGetFocusOwner();
        _fields.Find(field => field.GetLineEdit() == focused)?.Apply();
        ReleaseParameterFocus();
        if (_fields.Exists(field => !double.IsFinite(field.Value)))
        {
            _settingsStatus.Text = "Enter finite values before applying";
            _settingsStatus.AddThemeColorOverride("font_color", Amber);
            return;
        }

        _appliedParameters = PendingParameters;
        RefreshStatus();
        ApplyRequested?.Invoke(_appliedParameters);
    }

    private void RestoreDefaults()
    {
        ReleaseParameterFocus();
        _appliedParameters = DriveParameters.Default;
        _motorSpeed.SetValueNoSignal(_appliedParameters.MotorSpeed);
        _motorTorque.SetValueNoSignal(_appliedParameters.MotorTorque);
        _mass.SetValueNoSignal(_appliedParameters.Mass);
        _wheelDiameter.SetValueNoSignal(_appliedParameters.WheelDiameter);
        _wheelSpacing.SetValueNoSignal(_appliedParameters.WheelSpacing);
        _longitudinalTraction.SetValueNoSignal(_appliedParameters.LongitudinalTraction);
        _lateralTraction.SetValueNoSignal(_appliedParameters.LateralTraction);
        _rollingResistance.SetValueNoSignal(_appliedParameters.RollingResistance);
        RefreshStatus();
        ApplyRequested?.Invoke(_appliedParameters);
    }

    private void RefreshStatus()
    {
        bool pending = PendingParameters != _appliedParameters;
        _settingsStatus.Text = pending ? "Pending edits · Apply & reset to use" : "Showing active settings";
        _settingsStatus.AddThemeColorOverride("font_color", pending ? Amber : Muted);
    }

    private SpinBox AddField(GridContainer container, string name, string caption, double minimum, double maximum, double step, double value)
    {
        var label = Text(caption, 14, Ink);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        container.AddChild(label);

        var field = MakeNumberField(name, minimum, maximum, step, value);
        container.AddChild(field);
        _fields.Add(field);
        return field;
    }

    private static SpinBox MakeNumberField(
        string name, double minimum, double maximum, double step, double value, float width = 82f)
    {
        var field = new SpinBox
        {
            Name = name,
            MinValue = minimum,
            MaxValue = maximum,
            Step = step,
            Value = value,
            SelectAllOnFocus = true,
            Alignment = HorizontalAlignment.Right,
            CustomMinimumSize = new Vector2(width, 26f),
        };
        var editor = field.GetLineEdit();
        editor.AddThemeFontSizeOverride("font_size", 14);
        editor.AddThemeColorOverride("font_color", Ink);
        editor.AddThemeStyleboxOverride("normal", Box(new Color("#0c1723"), Border, 6f, 2f));
        editor.AddThemeStyleboxOverride("focus", Box(new Color("#111e2c"), Teal, 6f, 2f));
        editor.TextSubmitted += _ => editor.ReleaseFocus();
        return field;
    }

    private static GridContainer MakeGrid(string name, int columns)
    {
        var grid = new GridContainer { Name = name, Columns = columns };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 3);
        return grid;
    }

    private static void AddWheelHeaders(GridContainer grid)
    {
        grid.AddChild(Text("", 13, Muted));
        grid.AddChild(RightAlignedText("Left", Muted, 52f));
        grid.AddChild(RightAlignedText("Right", Muted, 52f));
    }

    private static WheelReading AddWheelReading(GridContainer grid, string caption)
    {
        var label = Text(caption, 13, Muted);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        grid.AddChild(label);
        var left = RightAlignedText("—", Ink, 52f);
        var right = RightAlignedText("—", Ink, 52f);
        grid.AddChild(left);
        grid.AddChild(right);
        return new WheelReading(left, right);
    }

    private static Label AddChassisReading(GridContainer grid, string caption, string name)
    {
        var label = Text(caption, 13, Muted);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        grid.AddChild(label);
        var value = RightAlignedText("—", Ink, 116f);
        value.Name = name;
        grid.AddChild(value);
        return value;
    }

    private static void UpdateWheelCondition(Label label, WheelDiagnostics diagnostic)
    {
        string condition = diagnostic.IsStalled ? "Stall" : diagnostic.IsSlipping ? "Slip" : "—";
        if (label.Text != condition)
        {
            label.Text = condition;
            label.AddThemeColorOverride("font_color", diagnostic.IsStalled || diagnostic.IsSlipping ? Amber : Muted);
        }
    }

    private static Label RightAlignedText(string value, Color color, float minimumWidth)
    {
        var label = Text(value, 13, color);
        label.HorizontalAlignment = HorizontalAlignment.Right;
        label.CustomMinimumSize = new Vector2(minimumWidth, 0f);
        return label;
    }

    private static Label Text(string value, int size, Color color)
    {
        var label = new Label
        {
            Text = value,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    private static Button MakeButton(string name, string caption, bool primary)
    {
        var button = new Button
        {
            Name = name,
            Text = caption,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, 32f),
            FocusMode = FocusModeEnum.None,
        };
        var background = primary ? new Color("#215548") : new Color("#1b2c3c");
        var hover = primary ? new Color("#296e5f") : new Color("#263b4e");
        var border = primary ? new Color("#428f7c") : Border;
        button.AddThemeStyleboxOverride("normal", Box(background, border, 9f, 4f));
        button.AddThemeStyleboxOverride("hover", Box(hover, border, 9f, 4f));
        button.AddThemeStyleboxOverride("pressed", Box(new Color("#122632"), border, 9f, 4f));
        button.AddThemeFontSizeOverride("font_size", 14);
        button.AddThemeColorOverride("font_color", Ink);
        return button;
    }

    private static StyleBoxFlat Box(Color fill, Color border, float horizontalMargin, float verticalMargin)
    {
        var box = new StyleBoxFlat { BgColor = fill, BorderColor = border };
        box.SetCornerRadiusAll(7);
        box.SetBorderWidthAll(1);
        box.ContentMarginLeft = horizontalMargin;
        box.ContentMarginRight = horizontalMargin;
        box.ContentMarginTop = verticalMargin;
        box.ContentMarginBottom = verticalMargin;
        return box;
    }

    private static void AddDivider(VBoxContainer container)
    {
        var divider = new HSeparator();
        divider.AddThemeStyleboxOverride("separator", new StyleBoxLine { Color = Border, Thickness = 1 });
        divider.AddThemeConstantOverride("separation", 7);
        container.AddChild(divider);
    }

    private static string FormatPower(float value) => value.ToString("+0%;-0%;0%", CultureInfo.InvariantCulture);

    private static string Format(double value) => value.ToString("F2", CultureInfo.InvariantCulture);
}


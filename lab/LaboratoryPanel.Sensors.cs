using Godot;
using System;
using System.Collections.Generic;
using LocalVector = System.Numerics.Vector3;

namespace ProjectActuate;

public partial class LaboratoryPanel
{
    private readonly record struct SensorRow(Label Status, Label Value);

    private readonly List<SensorConfiguration> _activeSensors = [];
    private readonly Dictionary<string, SensorConfiguration> _sensorDrafts = [];
    private readonly Dictionary<string, SensorRow> _sensorRows = [];
    private readonly Dictionary<string, SpinBox> _sensorFields = [];
    private GridContainer _sensorOverview = null!;
    private OptionButton _sensorSelector = null!;
    private GridContainer _sensorEditor = null!;
    private CheckButton _sensorEnabled = null!;
    private Button _applySensor = null!;
    private Label _sensorStatus = null!;
    private Label _encoderRate = null!;
    private SensorConfiguration? _formConfiguration;
    private SensorConfiguration? _formBaseline;
    private Label _sensorMotorPower = null!;
    private Label _sensorChassisYaw = null!;
    private Label _sensorChassisDisplacement = null!;
    private int _selectedSensor = -1;
    private bool _sensorApplyPending;

    public event Action<SensorConfiguration>? SensorApplyRequested;
    public event Action<bool>? SensorVisualizationChanged;

    private void BuildSensorPage(TabContainer tabs)
    {
        var sensors = new VBoxContainer { Name = "Sensors" };
        sensors.AddThemeConstantOverride("separation", 4);
        tabs.AddChild(sensors);
        sensors.AddChild(Text("Robot-observable readings", 15, Teal));

        _sensorOverview = MakeGrid("SensorOverview", 3);
        _sensorOverview.AddThemeConstantOverride("v_separation", 3);
        sensors.AddChild(_sensorOverview);

        var showRays = new CheckButton
        {
            Name = "ShowRangeRays",
            Text = "Show range rays",
            TooltipText = "Developer overlay showing each enabled distance sensor and its maximum range.",
            FocusMode = FocusModeEnum.None,
        };
        showRays.AddThemeFontSizeOverride("font_size", 13);
        showRays.Toggled += visible => SensorVisualizationChanged?.Invoke(visible);
        sensors.AddChild(showRays);
        AddDivider(sensors);
        sensors.AddChild(Text("Configure sensor", 15, Teal));

        _sensorSelector = new OptionButton { Name = "SensorSelector", FocusMode = FocusModeEnum.None };
        _sensorSelector.AddThemeFontSizeOverride("font_size", 14);
        _sensorSelector.ItemSelected += index => SelectSensor((int)index);
        sensors.AddChild(_sensorSelector);
        _encoderRate = Text("", 11, Muted);
        _encoderRate.Name = "SelectedEncoderRate";
        sensors.AddChild(_encoderRate);

        _sensorEditor = MakeGrid("SensorFields", 2);
        _sensorEditor.AddThemeConstantOverride("v_separation", 2);
        sensors.AddChild(_sensorEditor);
        _applySensor = MakeButton("ApplySensorSettings", "Apply sensor", true);
        _applySensor.TooltipText = "Apply on the next physics tick and clear this sensor's previous sample.";
        _applySensor.Pressed += ApplySensorSettings;
        sensors.AddChild(_applySensor);

        _sensorStatus = Text("", 12, Muted);
        _sensorStatus.Name = "SensorStatus";
        _sensorStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        sensors.AddChild(_sensorStatus);

        AddDivider(sensors);
        var motor = MakeGrid("MotorComparison", 2);
        _sensorMotorPower = AddChassisReading(motor, "Motor power L/R", "Command");
        sensors.AddChild(motor);
        sensors.AddChild(Text("Chassis ground truth", 15, Teal));
        var comparison = MakeGrid("ChassisComparison", 2);
        _sensorChassisYaw = AddChassisReading(comparison, "Yaw rate · rad/s", "Yaw");
        _sensorChassisDisplacement = AddChassisReading(comparison, "Displacement · m", "Displacement");
        sensors.AddChild(comparison);
    }

    public void InitializeSensors(IReadOnlyList<SensorConfiguration> configurations)
    {
        ClearChildren(_sensorOverview);
        _sensorSelector.Clear();
        _activeSensors.Clear();
        _sensorDrafts.Clear();
        _sensorRows.Clear();
        _selectedSensor = -1;
        _formConfiguration = null;
        _formBaseline = null;
        _sensorOverview.AddChild(Text("Sensor", 11, Muted));
        _sensorOverview.AddChild(Text("State · sim time", 11, Muted));
        _sensorOverview.AddChild(RightAlignedText("Reading", Muted, 0f));

        foreach (SensorConfiguration configuration in configurations)
        {
            _activeSensors.Add(configuration);
            _sensorSelector.AddItem(configuration.Id);

            var identity = Text(configuration.Id, 12, Ink);
            identity.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var status = Text(configuration.Enabled ? "Waiting" : "Disabled", 11, Muted);
            var value = RightAlignedText("—", Ink, 0f);
            value.AddThemeFontSizeOverride("font_size", 12);
            _sensorOverview.AddChild(identity);
            _sensorOverview.AddChild(status);
            _sensorOverview.AddChild(value);
            _sensorRows.Add(configuration.Id, new SensorRow(status, value));
        }

        bool hasSensors = _activeSensors.Count > 0;
        _sensorSelector.Disabled = !hasSensors;
        _applySensor.Disabled = !hasSensors;
        if (hasSensors)
        {
            SelectSensor(0);
        }
        else
        {
            ClearChildren(_sensorEditor);
            _sensorStatus.Text = "No sensors installed";
        }
    }

    public void UpdateSensors(IRobotSensors sensors)
    {
        foreach ((string id, SensorRow row) in _sensorRows)
        {
            SensorMeasurement? sample = sensors.ReadLatest(id);
            if (sample is null || sample.Status == SensorStatus.Pending)
            {
                row.Status.Text = sample is null ? "Disabled" : "Waiting";
            }
            else
            {
                string status = sample.Status == SensorStatus.NoReturn ? "No return" : sample.Status.ToString();
                row.Status.Text = FormattableString.Invariant($"{status} · {sample.Time:F3} s");
            }

            row.Value.Text = FormatSensorReading(sample);
        }

        if (_selectedSensor >= 0 && _activeSensors[_selectedSensor] is EncoderConfiguration encoder)
        {
            _encoderRate.Text = sensors.ReadLatest(encoder.Id) is EncoderMeasurement
                { Status: SensorStatus.Valid, AngularVelocity: double speed } reading
                ? FormattableString.Invariant($"Δ {reading.DeltaTicks} ticks · {speed:F2} rad/s")
                : "Tick change and shaft speed · —";
        }

        if (_sensorApplyPending)
        {
            RefreshSensorEditStatus();
        }
    }

    private static string FormatSensorReading(SensorMeasurement? sample)
    {
        if (sample is null || sample.Status is SensorStatus.Pending or SensorStatus.NoReturn)
        {
            return "—";
        }

        return sample switch
        {
            EncoderMeasurement encoder => FormattableString.Invariant($"{encoder.Ticks} ticks"),
            GyroscopeMeasurement gyro => FormattableString.Invariant($"{gyro.AngularVelocity:F3} rad/s"),
            DistanceMeasurement { Distance: double distance } => FormattableString.Invariant($"{distance:F3} m"),
            ContactMeasurement contact => contact.Pressed ? "Pressed" : "Clear",
            _ => "—",
        };
    }

    private void SelectSensor(int index)
    {
        if (_selectedSensor >= 0)
        {
            CommitFocusedSensorField();
            SensorConfiguration original = _activeSensors[_selectedSensor];
            _sensorDrafts[original.Id] = CaptureSensorDraft(original);
        }

        _selectedSensor = index;
        _sensorSelector.Select(index);
        ClearChildren(_sensorEditor);
        _sensorFields.Clear();

        SensorConfiguration selected = _activeSensors[index];
        SensorConfiguration draft = _sensorDrafts.GetValueOrDefault(selected.Id, selected);
        _encoderRate.Visible = selected is EncoderConfiguration;
        _encoderRate.Text = "Tick change and shaft speed · —";
        AddSensorCaption("Availability");
        _sensorEnabled = new CheckButton
        {
            Name = "Enabled",
            Text = "Enabled",
            ButtonPressed = draft.Enabled,
            FocusMode = FocusModeEnum.None,
        };
        _sensorEnabled.AddThemeFontSizeOverride("font_size", 13);
        _sensorEditor.AddChild(_sensorEnabled);
        AddSensorField("SamplingHz", "Sampling · Hz", 1, 60, 1, draft.FrequencyHz);

        switch (draft)
        {
            case EncoderConfiguration encoder:
                AddSensorField("TicksPerRevolution", "Ticks per revolution", 1, 4096, 1, encoder.TicksPerRevolution);
                break;
            case GyroscopeConfiguration gyro:
                AddSensorField("Resolution", "Resolution · rad/s", 0.001, 2, 0.001, gyro.Resolution);
                AddSensorField("Range", "Max magnitude · rad/s", 0.01, 30, 0.01, gyro.Range);
                break;
            case DistanceConfiguration distance:
                AddSensorField("Range", "Max range · m", 0.05, 30, 0.05, distance.Range);
                AddSensorField("Resolution", "Resolution · m", 0.001, 2, 0.001, distance.Resolution);
                AddMountFields(distance.Position);
                float horizontal = MathF.Sqrt(distance.Direction.X * distance.Direction.X + distance.Direction.Z * distance.Direction.Z);
                double yaw = Math.Atan2(-distance.Direction.X, -distance.Direction.Z) * 180 / Math.PI;
                double pitch = Math.Atan2(distance.Direction.Y, horizontal) * 180 / Math.PI;
                AddSensorField("YawDegrees", "Yaw · °", -180, 180, 1, yaw).TooltipText =
                    "Zero points forward. Positive values turn left.";
                AddSensorField("PitchDegrees", "Pitch · °", -90, 90, 1, pitch).TooltipText =
                    "Zero points horizontally. Positive values point upward.";
                break;
            case ContactConfiguration contact:
                AddMountFields(contact.Position);
                AddSensorField("Radius", "Contact radius · m", 0.02, 2, 0.01, contact.Radius);
                break;
        }

        _formConfiguration = draft;
        _formBaseline = ReadSensorFields(draft);
        _sensorEnabled.Toggled += _ => RefreshSensorEditStatus();
        foreach (SpinBox field in _sensorFields.Values)
        {
            field.ValueChanged += _ => RefreshSensorEditStatus();
        }

        RefreshSensorEditStatus();
    }

    private void AddSensorCaption(string caption)
    {
        var label = Text(caption, 13, Ink);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _sensorEditor.AddChild(label);
    }

    private SpinBox AddSensorField(string name, string caption, double minimum, double maximum, double step, double value)
    {
        AddSensorCaption(caption);
        var field = MakeNumberField(name, minimum, maximum, step, value);
        _sensorEditor.AddChild(field);
        _sensorFields.Add(name, field);
        return field;
    }

    private void AddMountFields(LocalVector position)
    {
        AddSensorCaption("X/Y/Z · m");
        var coordinates = new HBoxContainer { Name = "MountPosition" };
        coordinates.AddThemeConstantOverride("separation", 4);
        _sensorEditor.AddChild(coordinates);

        AddCoordinate("PositionX", "Local X · right is positive", position.X);
        AddCoordinate("PositionY", "Local Y · up is positive", position.Y);
        AddCoordinate("PositionZ", "Local Z · rearward is positive", position.Z);

        void AddCoordinate(string name, string tooltip, float value)
        {
            var field = MakeNumberField(name, -2, 2, 0.01, value, 57f);
            var editor = field.GetLineEdit();
            editor.AddThemeFontSizeOverride("font_size", 12);
            editor.AddThemeConstantOverride("minimum_character_width", 2);
            editor.AddThemeStyleboxOverride("normal", Box(new Color("#0c1723"), Border, 3f, 2f));
            editor.AddThemeStyleboxOverride("focus", Box(new Color("#111e2c"), Teal, 3f, 2f));
            field.TooltipText = tooltip;
            coordinates.AddChild(field);
            _sensorFields.Add(name, field);
        }
    }

    private void CommitFocusedSensorField()
    {
        Control? focus = GetViewport().GuiGetFocusOwner();
        foreach (SpinBox field in _sensorFields.Values)
        {
            if (field.GetLineEdit() == focus)
            {
                field.Apply();
                break;
            }
        }
        ReleaseParameterFocus();
    }

    private SensorConfiguration CaptureSensorDraft(SensorConfiguration selected)
    {
        SensorConfiguration fromFields = ReadSensorFields(selected);
        return fromFields == _formBaseline && _formConfiguration is { } configuration ? configuration : fromFields;
    }

    private SensorConfiguration ReadSensorFields(SensorConfiguration original)
    {
        bool enabled = _sensorEnabled.ButtonPressed;
        double frequency = Field("SamplingHz");
        string id = original.Id;
        return original.Kind switch
        {
            SensorKind.Encoder => new EncoderConfiguration(id, enabled, frequency, (int)Field("TicksPerRevolution")),
            SensorKind.Gyroscope => new GyroscopeConfiguration(id, enabled, frequency, Field("Resolution"), Field("Range")),
            SensorKind.Distance => new DistanceConfiguration(
                id, enabled, frequency, MountPosition(), MountDirection(), Field("Range"), Field("Resolution")),
            SensorKind.Contact => new ContactConfiguration(id, enabled, frequency, MountPosition(), Field("Radius")),
            _ => original,
        };
    }

    private double Field(string name) => _sensorFields[name].Value;

    private LocalVector MountPosition() =>
        new((float)Field("PositionX"), (float)Field("PositionY"), (float)Field("PositionZ"));

    private LocalVector MountDirection()
    {
        double yaw = Field("YawDegrees") * Math.PI / 180;
        double pitch = Field("PitchDegrees") * Math.PI / 180;
        double horizontal = Math.Cos(pitch);
        return new LocalVector(
            RoundDirectionComponent(-Math.Sin(yaw) * horizontal),
            RoundDirectionComponent(Math.Sin(pitch)),
            RoundDirectionComponent(-Math.Cos(yaw) * horizontal));
    }

    private static float RoundDirectionComponent(double value) => Math.Abs(value) < 1e-10 ? 0f : (float)value;

    private void ApplySensorSettings()
    {
        CommitFocusedSensorField();
        foreach (SpinBox field in _sensorFields.Values)
        {
            if (!double.IsFinite(field.Value))
            {
                SetSensorEditStatus("Enter finite values before applying", Amber);
                return;
            }
        }

        SensorConfiguration selected = _activeSensors[_selectedSensor];
        SensorConfiguration draft = CaptureSensorDraft(selected);
        if (draft is GyroscopeConfiguration gyro && gyro.Resolution > gyro.Range ||
            draft is DistanceConfiguration distance && distance.Resolution > distance.Range)
        {
            SetSensorEditStatus("Resolution must fit within range", Amber);
            return;
        }

        _sensorDrafts.Remove(selected.Id);
        if (draft == selected)
        {
            RefreshSensorEditStatus();
            return;
        }

        _activeSensors[_selectedSensor] = draft;
        _sensorApplyPending = true;
        SetSensorEditStatus("Applies on the next physics tick", Muted);
        SensorApplyRequested?.Invoke(draft);
    }

    private void RefreshSensorEditStatus()
    {
        _sensorApplyPending = false;
        if (_selectedSensor < 0)
        {
            return;
        }

        SensorConfiguration selected = _activeSensors[_selectedSensor];
        bool pending = CaptureSensorDraft(selected) != selected;
        SetSensorEditStatus(pending ? "Pending edits · Apply sensor to use" : "Showing active settings", pending ? Amber : Muted);
    }

    private void SetSensorEditStatus(string text, Color color)
    {
        _sensorStatus.Text = text;
        _sensorStatus.AddThemeColorOverride("font_color", color);
    }

    private static void ClearChildren(Node parent)
    {
        foreach (Node child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }
}


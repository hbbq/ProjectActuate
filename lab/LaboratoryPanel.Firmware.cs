using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ProjectActuate;

public partial class LaboratoryPanel
{
    private readonly Dictionary<MotionKind, MotionRequest> _motionDrafts = [];
    private readonly List<string> _motionSensorIds = [];
    private Func<MotionKind, string?, MotionAvailability>? _motionAvailability;
    private IRobotSensors? _motionSensors;
    private MotionKind _motionKind = MotionKind.DriveFor;
    private MotionResult _motionResult = new(null, MotionStatus.Idle, 0, null, null, "");
    private GridContainer _motionArguments = null!;
    private OptionButton _motionOperation = null!;
    private OptionButton? _motionSensor;
    private bool _motionSensorMissing;
    private SpinBox? _motionTarget;
    private SpinBox? _motionPower;
    private SpinBox? _motionTimeout;
    private SpinBox? _motionNoProgress;
    private Button _motionStart = null!;
    private Button _motionCancel = null!;
    private Label _motionRequirements = null!;
    private Label _motionAvailable = null!;
    private Label _motionRejection = null!;
    private Label _motionOwner = null!;
    private Label _motionStatus = null!;
    private Label _motionElapsed = null!;
    private Label _motionPercent = null!;
    private ProgressBar _motionProgress = null!;
    private Label _motionReason = null!;
    private Label _motionEstimate = null!;
    private Label _motionChassisDistance = null!;
    private Label _motionChassisRotation = null!;

    public event Action<MotionRequest>? FirmwareStartRequested;
    public event Action? FirmwareCancelRequested;
    public event Action? FirmwareStopRequested;

    private void BuildFirmwarePage(TabContainer tabs)
    {
        var firmware = new VBoxContainer { Name = "Firmware" };
        firmware.AddThemeConstantOverride("separation", 6);
        tabs.AddChild(firmware);

        var run = MakeGrid("Run", 2);
        _motionOwner = AddChassisReading(run, "Drive owner", "Owner");
        _motionStatus = AddChassisReading(run, "Run status", "Status");
        _motionElapsed = AddChassisReading(run, "Elapsed · sim time", "Elapsed");
        _motionPercent = AddChassisReading(run, "Progress", "Progress");
        firmware.AddChild(run);

        _motionProgress = new ProgressBar
        {
            Name = "ProgressBar",
            MaxValue = 1,
            Step = 0.001,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 5),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _motionProgress.AddThemeStyleboxOverride("background", Box(new Color("#0c1723"), Border, 0, 0));
        _motionProgress.AddThemeStyleboxOverride("fill", Box(new Color("#428f7c"), new Color("#428f7c"), 0, 0));
        firmware.AddChild(_motionProgress);
        _motionReason = FirmwareNote(firmware, "RunReason", Ink);

        AddDivider(firmware);
        firmware.AddChild(Text("Motion operation", 15, Teal));
        _motionOperation = new OptionButton { Name = "Operation", FocusMode = FocusModeEnum.None };
        _motionOperation.AddThemeFontSizeOverride("font_size", 14);
        foreach (MotionKind kind in Enum.GetValues<MotionKind>())
        {
            _motionOperation.AddItem(kind.ToString(), (int)kind);
        }

        _motionOperation.ItemSelected += index => SelectMotionOperation((MotionKind)_motionOperation.GetItemId((int)index));
        firmware.AddChild(_motionOperation);
        _motionRequirements = FirmwareNote(firmware, "Requirements", Muted);
        _motionAvailable = FirmwareNote(firmware, "Availability", Ink);
        _motionArguments = MakeGrid("Arguments", 2);
        firmware.AddChild(_motionArguments);

        var actions = new HBoxContainer { Name = "Actions" };
        actions.AddThemeConstantOverride("separation", 8);
        _motionStart = MakeButton("Start", "Start", true);
        _motionCancel = MakeButton("Cancel", "Cancel", false);
        var stop = MakeButton("Stop", "Stop", false);
        stop.AddThemeStyleboxOverride("normal", Box(new Color("#3d2c2b"), new Color("#684542"), 9, 4));
        stop.AddThemeStyleboxOverride("hover", Box(new Color("#573533"), new Color("#98625d"), 9, 4));
        _motionStart.Pressed += StartMotion;
        _motionCancel.Pressed += () =>
        {
            CommitFocusedMotionField();
            FirmwareCancelRequested?.Invoke();
        };
        stop.Pressed += () =>
        {
            CommitFocusedMotionField();
            FirmwareStopRequested?.Invoke();
        };
        _motionCancel.TooltipText = "Cancel the active operation and command zero power.";
        stop.TooltipText = "Command zero motor power. The chassis can keep moving as it brakes.";
        actions.AddChild(_motionStart);
        actions.AddChild(_motionCancel);
        actions.AddChild(stop);
        firmware.AddChild(actions);
        _motionRejection = FirmwareNote(firmware, "Rejection", Amber);

        AddDivider(firmware);
        firmware.AddChild(Text("Firmware estimate", 15, Teal));
        _motionEstimate = FirmwareNote(firmware, "Estimate", Ink);

        firmware.AddChild(Text("Developer ground truth", 15, Teal));
        var groundTruth = MakeGrid("GroundTruth", 2);
        _motionChassisDistance = AddChassisReading(groundTruth, "Chassis displacement", "Displacement");
        _motionChassisRotation = AddChassisReading(groundTruth, "Chassis rotation", "Rotation");
        firmware.AddChild(groundTruth);

        RenderMotionArguments(DefaultMotionRequest(_motionKind));
        UpdateFirmware(_motionResult, "—", 0, 0);
    }

    public void InitializeFirmware(Func<MotionKind, string?, MotionAvailability> availability, IRobotSensors sensors)
    {
        _motionAvailability = availability;
        _motionSensors = sensors;
        RefreshMotionSensors();
        RefreshMotionAvailability();
    }

    public void UpdateFirmware(MotionResult result, string owner, double chassisDisplacement, double chassisRotation)
    {
        _motionResult = result;
        _motionOwner.Text = owner;
        string status = result.Status == MotionStatus.TimedOut ? "Timed out" : result.Status.ToString();
        _motionStatus.Text = status;
        _motionStatus.TooltipText = result.Kind?.ToString() ?? "";
        _motionStatus.AddThemeColorOverride("font_color", result.Status switch
        {
            MotionStatus.Running or MotionStatus.Completed => Teal,
            MotionStatus.Blocked or MotionStatus.TimedOut or MotionStatus.Failed => Amber,
            _ => Ink,
        });
        _motionElapsed.Text = FormattableString.Invariant($"{result.Elapsed:F2} s");
        _motionPercent.Text = result.Progress is double progress
            ? FormattableString.Invariant($"{progress:P0}")
            : "—";
        _motionProgress.Value = result.Progress ?? 0;
        _motionReason.Text = string.IsNullOrEmpty(result.Reason) || result.Kind is null
            ? result.Reason ?? ""
            : $"{result.Kind} · {result.Reason}";
        _motionReason.Visible = _motionReason.Text.Length > 0;
        _motionEstimate.Text = result.Estimate is double estimate
            ? result.Kind switch
            {
                MotionKind.DriveDistance => FormattableString.Invariant($"Encoder distance · {estimate:F2} m"),
                MotionKind.TurnAngle => FormattableString.Invariant($"Gyro rotation · {ToDegrees(estimate):F1}°"),
                MotionKind.DriveUntilDistance => FormattableString.Invariant($"Range reading · {estimate:F2} m"),
                _ => "—",
            }
            : "—";
        _motionChassisDistance.Text = FormattableString.Invariant($"{chassisDisplacement:F2} m");
        _motionChassisRotation.Text = FormattableString.Invariant($"{ToDegrees(chassisRotation):F1}°");
        RefreshMotionSensors(CurrentMotionSensor);
        RefreshMotionAvailability();
    }

    public void ShowFirmwareRejection(string reason)
    {
        _motionRejection.Text = reason;
        _motionRejection.Visible = !string.IsNullOrEmpty(reason);
    }

    private void SelectMotionOperation(MotionKind kind)
    {
        CommitFocusedMotionField();
        _motionDrafts[_motionKind] = CaptureMotionRequest();
        _motionKind = kind;
        ShowFirmwareRejection("");
        RenderMotionArguments(_motionDrafts.GetValueOrDefault(kind) ?? DefaultMotionRequest(kind));
    }

    private void RenderMotionArguments(MotionRequest draft)
    {
        ClearChildren(_motionArguments);
        _motionArguments.Visible = draft.Kind != MotionKind.Stop;
        _motionSensor = null;
        _motionSensorIds.Clear();
        _motionTarget = null;
        _motionPower = null;
        _motionTimeout = null;
        _motionNoProgress = null;

        var kind = draft.Kind;
        string requirements = kind switch
        {
            MotionKind.DriveFor => "Drive system · simulation clock",
            MotionKind.TurnFor => "Differential drive · simulation clock",
            MotionKind.DriveDistance => "Drive system · two encoders · wheel geometry",
            MotionKind.TurnAngle => "Differential drive · yaw gyroscope",
            MotionKind.DriveUntilDistance => "Drive system · selected range sensor",
            MotionKind.DriveUntilContact => "Drive system · selected contact sensor",
            MotionKind.Wait => "Simulation clock · zero motor power",
            _ => "Motor command interface · zero power",
        };
        _motionRequirements.Text = requirements;

        _motionTarget = kind switch
        {
            MotionKind.DriveFor or MotionKind.TurnFor or MotionKind.Wait =>
                AddMotionField("Target", "Duration · s", 0.01, 120, 0.01, draft.Target),
            MotionKind.DriveDistance => AddMotionField("Target", "Distance · m", -50, 50, 0.01, draft.Target),
            MotionKind.TurnAngle => AddMotionField("Target", "Relative angle · °", -720, 720, 1, ToDegrees(draft.Target)),
            MotionKind.DriveUntilDistance => AddMotionField("Target", "Range threshold · m", 0, 30, 0.01, draft.Target),
            _ => null,
        };

        if (kind is not (MotionKind.Wait or MotionKind.Stop))
        {
            bool targetSetsDirection = kind is MotionKind.DriveDistance or MotionKind.TurnAngle;
            _motionPower = AddMotionField("Power", "Motor power · %", targetSetsDirection ? 0 : -100, 100, 0.1, draft.Power * 100);
            _motionPower.TooltipText = kind switch
            {
                MotionKind.TurnFor => "Positive turns left. Negative turns right.",
                MotionKind.TurnAngle => "The angle's sign sets direction. Positive angles turn left.",
                MotionKind.DriveDistance => "The distance's sign sets direction. Positive distances drive forward.",
                _ => "Positive drives forward. Negative drives backward.",
            };
        }

        if (kind is MotionKind.DriveDistance or MotionKind.TurnAngle or MotionKind.DriveUntilDistance or MotionKind.DriveUntilContact)
        {
            _motionTimeout = AddMotionField("Timeout", "Timeout · s", 0.05, 120, 0.05, draft.Timeout);
        }

        if (kind is MotionKind.DriveDistance or MotionKind.TurnAngle)
        {
            _motionNoProgress = AddMotionField("NoProgressTimeout", "No progress · s", 0.05, 120, 0.05, draft.NoProgressTimeout);
            _motionNoProgress.TooltipText = "How long firmware allows insufficient measured progress.";
        }

        if (kind is MotionKind.DriveUntilDistance or MotionKind.DriveUntilContact)
        {
            AddMotionCaption("Sensor");
            _motionSensor = new OptionButton
            {
                Name = "Sensor",
                FocusMode = FocusModeEnum.None,
                TooltipText = "Any enabled sensor of this type is eligible. Verify its mount on the Sensors tab.",
            };
            _motionSensor.AddThemeFontSizeOverride("font_size", 13);
            _motionSensor.ItemSelected += _ =>
            {
                ShowFirmwareRejection("");
                RefreshMotionAvailability();
            };
            _motionArguments.AddChild(_motionSensor);
            RefreshMotionSensors(draft.SensorId);
        }

        RefreshMotionAvailability();
    }

    private void RefreshMotionSensors(string? selectedId = null)
    {
        if (_motionSensor is null)
        {
            return;
        }

        SensorKind kind = _motionKind == MotionKind.DriveUntilDistance ? SensorKind.Distance : SensorKind.Contact;
        List<string> ids = _motionSensors?.AvailableSensors
            .Where(sensor => sensor.Kind == kind)
            .Select(sensor => sensor.Id).ToList() ?? [];
        bool missing = selectedId is not null && !ids.Contains(selectedId);
        if (missing)
        {
            ids.Insert(0, selectedId!);
        }

        // Recreate options only when the hardware catalog or displayed availability changes.
        if (_motionSensor.ItemCount > 0 && missing == _motionSensorMissing && ids.SequenceEqual(_motionSensorIds))
        {
            return;
        }

        _motionSensorIds.Clear();
        _motionSensorIds.AddRange(ids);
        _motionSensorMissing = missing;
        _motionSensor.Clear();
        if (ids.Count == 0)
        {
            _motionSensor.AddItem("No enabled sensor");
            _motionSensor.Select(0);
            _motionSensor.Disabled = true;
            return;
        }

        foreach (string id in ids)
        {
            _motionSensor.AddItem(missing && id == selectedId ? $"{id} (unavailable)" : id);
        }

        _motionSensor.Select(selectedId is null ? 0 : _motionSensorIds.IndexOf(selectedId));
        _motionSensor.Disabled = false;
    }

    private string? CurrentMotionSensor => _motionSensor is not null
        && _motionSensor.Selected >= 0 && _motionSensor.Selected < _motionSensorIds.Count
        ? _motionSensorIds[_motionSensor.Selected] : null;

    private void RefreshMotionAvailability()
    {
        MotionAvailability availability = _motionAvailability?.Invoke(_motionKind, CurrentMotionSensor)
            ?? new MotionAvailability(false, "Waiting for robot hardware.");
        _motionAvailable.Text = availability.Available ? "Available" : availability.Reason;
        _motionAvailable.AddThemeColorOverride("font_color", availability.Available ? Teal : Amber);
        bool running = _motionResult.Status == MotionStatus.Running;
        _motionStart.Disabled = !availability.Available || (running && _motionKind != MotionKind.Stop);
        _motionCancel.Disabled = !running;
    }

    private void StartMotion()
    {
        CommitFocusedMotionField();
        ShowFirmwareRejection("");
        FirmwareStartRequested?.Invoke(CaptureMotionRequest());
    }

    private void CommitFocusedMotionField()
    {
        var focused = GetViewport().GuiGetFocusOwner();
        foreach (Node child in _motionArguments.GetChildren())
        {
            if (child is SpinBox field && field.GetLineEdit() == focused)
            {
                field.Apply();
                break;
            }
        }

        ReleaseParameterFocus();
    }

    private MotionRequest CaptureMotionRequest()
    {
        var defaults = DefaultMotionRequest(_motionKind);
        double target = _motionTarget?.Value ?? defaults.Target;
        if (_motionKind == MotionKind.TurnAngle)
        {
            target *= Math.PI / 180;
        }

        return new MotionRequest(
            _motionKind, target, _motionPower is null ? defaults.Power : _motionPower.Value / 100,
            _motionTimeout?.Value ?? defaults.Timeout, CurrentMotionSensor,
            _motionNoProgress?.Value ?? defaults.NoProgressTimeout);
    }

    private static MotionRequest DefaultMotionRequest(MotionKind kind) => kind switch
    {
        MotionKind.DriveFor or MotionKind.TurnFor or MotionKind.DriveDistance => new(kind, Target: 1, Power: 0.5),
        MotionKind.TurnAngle => new(kind, Target: Math.PI / 2, Power: 0.45),
        MotionKind.DriveUntilDistance => new(kind, Target: 0.45, Power: 0.35),
        MotionKind.DriveUntilContact => new(kind, Power: 0.35),
        MotionKind.Wait => new(kind, Target: 1),
        _ => new(kind),
    };

    private SpinBox AddMotionField(string name, string title, double minimum, double maximum, double step, double value)
    {
        AddMotionCaption(title);
        var field = MakeNumberField(name, minimum, maximum, step, value);
        _motionArguments.AddChild(field);
        return field;
    }

    private void AddMotionCaption(string title)
    {
        var label = Text(title, 13, Ink);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _motionArguments.AddChild(label);
    }

    private static Label FirmwareNote(VBoxContainer container, string name, Color color)
    {
        var label = Text("", 13, color);
        label.Name = name;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        container.AddChild(label);
        return label;
    }

    private static double ToDegrees(double radians) => radians * 180 / Math.PI;
}

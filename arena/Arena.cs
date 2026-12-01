using Godot;
using ProjectActuate.RobotApi;
using System.Collections.Generic;
using System.Linq;

namespace ProjectActuate;

public partial class Arena : Node3D
{
    private const float ChassisHalfHeight = 0.35f;
    private const float ChassisWidth = 0.72f;
    private const float WheelWidth = 0.16f;
    private const uint DriveSurfaceLayer = 1u << 1;

    private readonly DifferentialDrive _drive = new();
    private RigidBody3D _robot = null!;
    private RigidBody3D _crate = null!;
    private Node3D _leftWheel = null!;
    private Node3D _rightWheel = null!;
    private BoxShape3D _chassisShape = null!;
    private LaboratoryPanel _panel = null!;
    private IMotorHardware? _externalDrive;
    private MotionRunner _firmware = null!;
    private VirtualRobotAdapter _robotApi = null!;
    private bool _contractDriveActive;
    private readonly Dictionary<string, int> _sensorRevisions = new(System.StringComparer.Ordinal);
    private bool _keyboardReleaseRequired;
    private Vector3 _firmwareStartPosition;
    private Vector3 _firmwareStartHeading;
    private Vector3 _lastFirmwareHeading;
    private double _firmwareDisplacement;
    private double _firmwareRotation;
    private PhysicsRayQueryParameters3D _groundProbe = null!;
    private Transform3D _robotSpawn;
    private Transform3D _crateSpawn;
    private Vector2 _lastPosition;
    private bool _keyboardControlEnabled = true;
    private bool _resetRequested;
    private DriveParameters? _pendingResetParameters;
    private int _telemetryTicks;
    private Rid _physicsSpace;
    private bool _worldPhysicsSuspended;
    private bool? _queuedStepWithCpu;
    private bool _stepSyncPending;
    private SensorBank _sensors = null!;
    private RangeRayOverlay _rangeOverlay = null!;
    private readonly Dictionary<string, SensorConfiguration> _pendingSensorChanges = new(System.StringComparer.Ordinal);

    public IMotorHardware Motors => _externalDrive ??= new ExternalDrive(this);
    public MotionResult FirmwareResult => _firmware.Result;
    public IRobot Robot => _robotApi;
    public AvmLaboratory Avm { get; private set; } = null!;
    public IRobotSensors Sensors => _sensors;
    public IReadOnlyList<SensorConfiguration> SensorConfigurations => _sensors.Configurations;
    public WheelDiagnostics LeftDriveDiagnostics => _drive.LeftDiagnostics;
    public WheelDiagnostics RightDriveDiagnostics => _drive.RightDiagnostics;
    public DriveParameters Parameters { get; private set; } = DriveParameters.Default;
    public float TravelledDistance { get; private set; }
    public float Displacement { get; private set; }
    public bool IsDebugPaused { get; private set; }
    public bool IsSimulationStepPending => _queuedStepWithCpu.HasValue || _stepSyncPending;
    public string DriveOwner => Avm.OwnsDrive ? "AVM" : _firmware.IsActive ? "Firmware"
        : _contractDriveActive ? "Robot contract"
        : KeyboardControlEnabled ? "Keyboard" : "External";

    public bool KeyboardControlEnabled
    {
        get => _keyboardControlEnabled;
        set
        {
            if (_keyboardControlEnabled != value)
            {
                if (_firmware?.IsActive != true && !_contractDriveActive)
                {
                    _drive.SetMotorPowers(0f, 0f);
                }
                _keyboardControlEnabled = value;
                if (!value)
                {
                    _keyboardReleaseRequired = false;
                }
            }
        }
    }

    public override void _Ready()
    {
        _physicsSpace = GetWorld3D().Space;
        _robot = GetNode<RigidBody3D>("Robot");
        _crate = GetNode<RigidBody3D>("Crate");
        _leftWheel = _robot.GetNode<Node3D>("LeftWheel");
        _rightWheel = _robot.GetNode<Node3D>("RightWheel");
        _chassisShape = (BoxShape3D)_robot.GetNode<CollisionShape3D>("Collision").Shape;
        _robotSpawn = _robot.GlobalTransform;
        _crateSpawn = _crate.GlobalTransform;
        _lastPosition = PlanarPosition(_robotSpawn.Origin);
        _groundProbe = new PhysicsRayQueryParameters3D { CollisionMask = DriveSurfaceLayer };

        var sensorSources = new ArenaSensorSources(_robot, GetNode<StaticBody3D>("Floor"), Motors);
        _sensors = new SensorBank(ReferenceSensorConfiguration.Create(), sensorSources.ReadShaft,
            sensorSources.ReadLocalYawRate, sensorSources.ReadDistance, sensorSources.ReadContact);
        _firmware = new MotionRunner(_drive, Sensors, ReadDriveProfile, ReadSensorInfo);
        _robotApi = new VirtualRobotAdapter(() => _sensors.Time, () => SensorConfigurations, Sensors, ReadDriveProfile,
            GetFirmwareAvailability, StartFirmwareCore, () => _firmware.Result, CancelFirmwareCore, SetContractMotorPower);
        Avm = new AvmLaboratory(Robot, CanAvmActuate);
        _rangeOverlay = new RangeRayOverlay(_robot);
        _rangeOverlay.Update(SensorConfigurations);

        _panel = new LaboratoryPanel { Name = "LaboratoryPanel" };
        _panel.ApplyRequested += RequestReset;
        GetNode<CanvasLayer>("HUD").AddChild(_panel);
        _panel.SensorApplyRequested += RequestSensorConfiguration;
        _panel.SensorVisualizationChanged += _rangeOverlay.SetVisible;
        _panel.InitializeSensors(SensorConfigurations);
        _panel.InitializeFirmware(GetFirmwareAvailability, Sensors);
        _panel.InitializeContract(Robot);
        _panel.InitializeCpu(this);
        _panel.FirmwareStartRequested += StartFirmwareFromPanel;
        _panel.FirmwareCancelRequested += CancelFirmware;
        _panel.FirmwareStopRequested += StopFirmware;
        ApplyChassisParameters();
        RefreshTelemetry();
    }

    public override void _ExitTree()
    {
        SetWorldPhysicsSuspended(false);
    }

    public void DebugPause()
    {
        IsDebugPaused = true;
    }

    public bool DebugStepInstruction()
    {
        if (!IsDebugPaused || IsSimulationStepPending)
        {
            return false;
        }

        bool retired = Avm.DebugStepInstruction();
        RefreshTelemetry();
        return retired;
    }

    public bool DebugStepSimulation(bool executeCpu)
    {
        if (!IsDebugPaused || IsSimulationStepPending)
        {
            return false;
        }

        _queuedStepWithCpu = executeCpu;
        return true;
    }

    public void ResumeSimulation()
    {
        if (!IsSimulationStepPending)
        {
            IsDebugPaused = false;
        }
    }

    public void EmergencyStop()
    {
        Avm.PrepareEmergencyStop();
        StopFirmware();
        RefreshTelemetry();
    }

    public override void _UnhandledInput(InputEvent inputEvent)
    {
        if (inputEvent.IsActionPressed("reset_arena"))
        {
            RequestReset();
        }

        if (inputEvent is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            _panel.ReleaseParameterFocus();
        }
    }

    public void RequestReset(DriveParameters? parameters = null)
    {
        parameters?.Validate();
        _pendingResetParameters = parameters ?? _pendingResetParameters;
        _resetRequested = true;
    }

    public void RequestSensorConfiguration(SensorConfiguration configuration)
    {
        _sensors.ValidateConfiguration(configuration);
        _pendingSensorChanges[configuration.Id] = configuration;
    }

    public MotionAvailability GetFirmwareAvailability(MotionKind kind, string? sensorId = null) =>
        _firmware.GetAvailability(kind, sensorId);

    public bool TryStartFirmware(MotionRequest request, out string rejection)
    {
        var submission = Robot.Submit(VirtualRobotCommands.FromMotion(request));
        rejection = submission.Accepted ? "" : submission.Message;
        _panel.RefreshContract();
        return submission.Accepted;
    }

    private bool StartFirmwareCore(MotionRequest request, out string rejection)
    {
        UpdateFirmwareGroundTruth();
        if (!_firmware.TryStart(request, _sensors.Time, out rejection))
        {
            return false;
        }

        if (!Avm.IsIssuingCommand)
        {
            Avm.LoseControl("Drive taken by another controller.");
        }
        _contractDriveActive = false;
        if (request.Kind == MotionKind.Stop)
        {
            _keyboardReleaseRequired = KeyboardControlEnabled;
        }
        else
        {
            _firmwareStartPosition = _robot.GlobalPosition;
            _firmwareStartHeading = _lastFirmwareHeading = -_robot.GlobalBasis.Z;
            _firmwareDisplacement = 0d;
            _firmwareRotation = 0d;
        }
        RefreshFirmwareTelemetry();
        return true;
    }

    public void CancelFirmware()
    {
        if (Robot.ActiveOperation is { } operation)
        {
            Robot.Cancel(operation.Id);
            _panel.RefreshContract();
        }
    }

    private void CancelFirmwareCore()
    {
        if (!Avm.IsIssuingCommand)
        {
            Avm.LoseControl("AVM operation cancelled by another controller.");
        }
        UpdateFirmwareGroundTruth();
        _firmware.Cancel("Cancelled by operator.");
        _keyboardReleaseRequired = KeyboardControlEnabled;
        RefreshFirmwareTelemetry();
    }

    public void StopFirmware() => TryStartFirmware(new(MotionKind.Stop), out _);

    private void SetContractMotorPower(string motorId, float power)
    {
        if (!Avm.IsIssuingCommand && Avm.OwnsDrive)
        {
            Avm.LoseControl("Direct power taken by another controller.");
            _contractDriveActive = false;
        }
        float left = _contractDriveActive ? _drive.Left.Command : 0f;
        float right = _contractDriveActive ? _drive.Right.Command : 0f;
        _contractDriveActive = true;
        if (motorId == VirtualRobotAdapter.LeftMotorId)
        {
            left = power;
        }
        else
        {
            right = power;
        }
        _drive.SetMotorPowers(left, right);
    }

    private void StartFirmwareFromPanel(MotionRequest request)
    {
        if (!TryStartFirmware(request, out string rejection))
        {
            _panel.ShowFirmwareRejection(rejection);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsDebugPaused)
        {
            // Godot publishes the last Jolt step before these callbacks and integrates
            // the next step after them. Leave the space active only across that interval.
            bool enteringPause = !_worldPhysicsSuspended;
            _stepSyncPending = false;
            if (_resetRequested)
            {
                SetWorldPhysicsSuspended(true);
                ApplyPendingSensorConfiguration();
                ResetExperiment();
            }
            else if (_queuedStepWithCpu is bool executeCpu)
            {
                _queuedStepWithCpu = null;
                _stepSyncPending = true;
                SetWorldPhysicsSuspended(false);
                AdvanceSimulation(delta, executeCpu);
            }
            else
            {
                SetWorldPhysicsSuspended(true);
                if (enteringPause)
                {
                    RefreshTelemetry();
                }
            }
            return;
        }

        SetWorldPhysicsSuspended(false);
        AdvanceSimulation(delta, executeCpu: true);
    }

    private void SetWorldPhysicsSuspended(bool suspended)
    {
        if (_worldPhysicsSuspended != suspended)
        {
            PhysicsServer3D.SpaceSetActive(_physicsSpace, !suspended);
            _worldPhysicsSuspended = suspended;
        }
    }

    private void AdvanceSimulation(double delta, bool executeCpu)
    {
        ApplyPendingSensorConfiguration();
        if (_resetRequested)
        {
            ResetExperiment();
            return;
        }

        // Sample the shaft and chassis state from the same completed physics step.
        _sensors.Advance(delta);

        UpdateFirmwareGroundTruth();
        UpdateDriveControl();
        _robotApi.ObserveMotion();
        if (executeCpu)
        {
            Avm.Tick(delta);
        }

        Vector3 position = _robot.GlobalPosition;
        Vector2 planarPosition = PlanarPosition(position);
        TravelledDistance += planarPosition.DistanceTo(_lastPosition);
        Displacement = planarPosition.DistanceTo(PlanarPosition(_robotSpawn.Origin));
        _lastPosition = planarPosition;

        _groundProbe.From = position;
        _groundProbe.To = position + Vector3.Down * (ChassisHalfHeight + 0.04f);
        bool grounded = _robot.GetWorld3D().DirectSpaceState.IntersectRay(_groundProbe).Count > 0;
        _drive.Step(_robot, Parameters, (float)delta, grounded);

        UpdateWheelRotation(_leftWheel, Motors.Left.ShaftRotation);
        UpdateWheelRotation(_rightWheel, Motors.Right.ShaftRotation);
        if (++_telemetryTicks >= 6 && !_stepSyncPending)
        {
            RefreshTelemetry();
        }
    }

    private void ResetExperiment()
    {
        _resetRequested = false;
        if (_pendingResetParameters is { } parameters)
        {
            Parameters = parameters;
            _pendingResetParameters = null;
            ApplyChassisParameters();
        }

        ResetBody(_robot, _robotSpawn);
        ResetBody(_crate, _crateSpawn);
        _robotApi.Reset(() =>
        {
            _firmware.Reset();
            _sensors.Reset();
        });
        Avm.ArenaReset();
        _contractDriveActive = false;
        _keyboardReleaseRequired = KeyboardControlEnabled;
        _firmwareDisplacement = 0d;
        _firmwareRotation = 0d;
        _drive.Reset();
        _leftWheel.Rotation = Vector3.Zero;
        _rightWheel.Rotation = Vector3.Zero;
        TravelledDistance = 0f;
        Displacement = 0f;
        _lastPosition = PlanarPosition(_robotSpawn.Origin);
        RefreshTelemetry();
    }

    private void ApplyPendingSensorConfiguration()
    {
        if (_pendingSensorChanges.Count == 0)
        {
            return;
        }

        foreach (var configuration in _pendingSensorChanges.Values)
        {
            var previous = SensorConfigurations.First(sensor => sensor.Id == configuration.Id);
            if (previous == configuration)
            {
                continue;
            }

            _sensors.Configure(configuration);
            _robotApi.ComponentChanged(previous, configuration);
            _sensorRevisions[configuration.Id] = _sensorRevisions.GetValueOrDefault(configuration.Id) + 1;
        }

        _pendingSensorChanges.Clear();
        _rangeOverlay.Update(SensorConfigurations);
    }

    private void ApplyChassisParameters()
    {
        _robot.Mass = Parameters.Mass;
        Vector3 size = _chassisShape.Size;
        size.X = Mathf.Max(ChassisWidth, Parameters.WheelSpacing + WheelWidth);
        _chassisShape.Size = size;

        float radius = Parameters.WheelDiameter * 0.5f;
        Vector3 left = new(-Parameters.WheelSpacing * 0.5f, radius - ChassisHalfHeight, 0f);
        _leftWheel.Position = left;
        _rightWheel.Position = new Vector3(-left.X, left.Y, left.Z);
        Vector3 scale = new(1f, Parameters.WheelDiameter, Parameters.WheelDiameter);
        _leftWheel.Scale = scale;
        _rightWheel.Scale = scale;
    }

    private void RefreshTelemetry()
    {
        _telemetryTicks = 0;
        _panel.UpdateTelemetry(Motors.Left, Motors.Right, LeftDriveDiagnostics, RightDriveDiagnostics,
            _robot.LinearVelocity, _robot.AngularVelocity.Y, Displacement, TravelledDistance);
        _panel.UpdateSensors(Sensors);
        RefreshFirmwareTelemetry();
        _panel.RefreshContract();
        _panel.RefreshCpu();
    }

    private bool CanAvmActuate()
    {
        if (_contractDriveActive && !Avm.OwnsDrive)
        {
            return false;
        }

        var command = KeyboardDrive.Read(!KeyboardControlEnabled || _panel.IsEditingParameter);
        return (command.Left == 0f && command.Right == 0f) || _keyboardReleaseRequired;
    }

    private void UpdateDriveControl()
    {
        bool editing = _panel.IsEditingParameter;
        (float left, float right) = KeyboardDrive.Read(!KeyboardControlEnabled || editing);
        bool hasKeyboardCommand = left != 0f || right != 0f;
        if (_keyboardReleaseRequired && KeyboardControlEnabled && !editing && !hasKeyboardCommand)
        {
            _keyboardReleaseRequired = false;
        }

        if (hasKeyboardCommand && !_keyboardReleaseRequired)
        {
            Avm.LoseControl("Drive taken by keyboard.");
        }

        if (_firmware.IsActive)
        {
            if (hasKeyboardCommand && !_keyboardReleaseRequired)
            {
                _firmware.Cancel("Manual keyboard override.");
                _robotApi.ObserveMotion("manual_override");
                _drive.SetMotorPowers(left, right);
            }
            else
            {
                _firmware.Update(_sensors.Time);
            }
        }
        else if (KeyboardControlEnabled && (!_contractDriveActive || hasKeyboardCommand && !_keyboardReleaseRequired))
        {
            _contractDriveActive = false;
            _drive.SetMotorPowers(_keyboardReleaseRequired ? 0f : left, _keyboardReleaseRequired ? 0f : right);
        }
    }

    private MotionDriveProfile ReadDriveProfile() => new(
        true, true, Parameters.WheelDiameter, 1d,
        ArenaSensorSources.LeftEncoderId, ArenaSensorSources.RightEncoderId, "gyro.yaw");

    private FirmwareSensorInfo? ReadSensorInfo(string id)
    {
        var config = SensorConfigurations.FirstOrDefault(sensor => sensor.Id == id && sensor.Enabled);
        if (config is null)
        {
            return null;
        }
        int ticksPerRevolution = config is EncoderConfiguration encoder ? encoder.TicksPerRevolution : 0;
        return new FirmwareSensorInfo(id, config.Kind, config.FrequencyHz, ticksPerRevolution,
            _sensorRevisions.GetValueOrDefault(id));
    }

    private void UpdateFirmwareGroundTruth()
    {
        if (!_firmware.IsActive)
        {
            return;
        }

        Vector3 heading = -_robot.GlobalBasis.Z;
        _firmwareRotation += _lastFirmwareHeading.SignedAngleTo(heading, Vector3.Up);
        _firmwareDisplacement = (_robot.GlobalPosition - _firmwareStartPosition).Dot(_firmwareStartHeading);
        _lastFirmwareHeading = heading;
    }

    private void RefreshFirmwareTelemetry()
    {
        _panel.UpdateFirmware(_firmware.Result, DriveOwner, _firmwareDisplacement, _firmwareRotation);
    }

    private sealed class ExternalDrive(Arena arena) : IMotorHardware
    {
        public MotorState Left => arena._drive.Left;
        public MotorState Right => arena._drive.Right;

        public void SetMotorPowers(float left, float right)
        {
            if (arena._firmware?.IsActive != true && !arena._contractDriveActive)
            {
                arena._drive.SetMotorPowers(left, right);
            }
        }
    }

    private static Vector2 PlanarPosition(Vector3 position) => new(position.X, position.Z);

    private static void UpdateWheelRotation(Node3D wheel, double shaftRotation)
    {
        wheel.Rotation = new Vector3((float)(-shaftRotation % System.Math.Tau), 0f, 0f);
    }

    private static void ResetBody(RigidBody3D body, Transform3D spawn)
    {
        body.GlobalTransform = spawn;
        body.LinearVelocity = Vector3.Zero;
        body.AngularVelocity = Vector3.Zero;
        body.Sleeping = false;
        body.ResetPhysicsInterpolation();
    }
}

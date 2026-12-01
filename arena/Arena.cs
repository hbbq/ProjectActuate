using Godot;
using System.Collections.Generic;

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
    private KeyboardDrive _keyboard = null!;
    private PhysicsRayQueryParameters3D _groundProbe = null!;
    private Transform3D _robotSpawn;
    private Transform3D _crateSpawn;
    private Vector2 _lastPosition;
    private bool _keyboardControlEnabled = true;
    private bool _resetRequested;
    private DriveParameters? _pendingResetParameters;
    private int _telemetryTicks;
    private SensorBank _sensors = null!;
    private RangeRayOverlay _rangeOverlay = null!;
    private readonly Dictionary<string, SensorConfiguration> _pendingSensorChanges = new(System.StringComparer.Ordinal);

    public IMotorHardware Motors => _drive;
    public IRobotSensors Sensors => _sensors;
    public IReadOnlyList<SensorConfiguration> SensorConfigurations => _sensors.Configurations;
    public WheelDiagnostics LeftDriveDiagnostics => _drive.LeftDiagnostics;
    public WheelDiagnostics RightDriveDiagnostics => _drive.RightDiagnostics;
    public DriveParameters Parameters { get; private set; } = DriveParameters.Default;
    public float TravelledDistance { get; private set; }
    public float Displacement { get; private set; }

    public bool KeyboardControlEnabled
    {
        get => _keyboardControlEnabled;
        set
        {
            if (_keyboardControlEnabled != value)
            {
                _drive.SetMotorPowers(0f, 0f);
                _keyboardControlEnabled = value;
            }
        }
    }

    public override void _Ready()
    {
        _robot = GetNode<RigidBody3D>("Robot");
        _crate = GetNode<RigidBody3D>("Crate");
        _leftWheel = _robot.GetNode<Node3D>("LeftWheel");
        _rightWheel = _robot.GetNode<Node3D>("RightWheel");
        _chassisShape = (BoxShape3D)_robot.GetNode<CollisionShape3D>("Collision").Shape;
        _robotSpawn = _robot.GlobalTransform;
        _crateSpawn = _crate.GlobalTransform;
        _lastPosition = PlanarPosition(_robotSpawn.Origin);
        _keyboard = new KeyboardDrive(Motors);
        _groundProbe = new PhysicsRayQueryParameters3D { CollisionMask = DriveSurfaceLayer };

        var sensorSources = new ArenaSensorSources(_robot, GetNode<StaticBody3D>("Floor"), Motors);
        _sensors = new SensorBank(ReferenceSensorConfiguration.Create(), sensorSources.ReadShaft,
            sensorSources.ReadLocalYawRate, sensorSources.ReadDistance, sensorSources.ReadContact);
        _rangeOverlay = new RangeRayOverlay(_robot);
        _rangeOverlay.Update(SensorConfigurations);

        _panel = new LaboratoryPanel { Name = "LaboratoryPanel" };
        _panel.ApplyRequested += RequestReset;
        GetNode<CanvasLayer>("HUD").AddChild(_panel);
        _panel.SensorApplyRequested += RequestSensorConfiguration;
        _panel.SensorVisualizationChanged += _rangeOverlay.SetVisible;
        _panel.InitializeSensors(SensorConfigurations);
        ApplyChassisParameters();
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

    public override void _PhysicsProcess(double delta)
    {
        ApplyPendingSensorConfiguration();
        if (_resetRequested)
        {
            ResetExperiment();
            return;
        }

        // Sample the shaft and chassis state from the same completed physics step.
        _sensors.Advance(delta);

        if (KeyboardControlEnabled)
        {
            _keyboard.Update(_panel.IsEditingParameter);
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
        if (++_telemetryTicks >= 6)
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
        _drive.Reset();
        _sensors.Reset();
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
            _sensors.Configure(configuration);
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

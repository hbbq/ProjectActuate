using System.Collections.Generic;
using Godot;

namespace ProjectActuate;

// Developer visualization of configured mounts and ranges. It has no physics shapes.
internal sealed class RangeRayOverlay
{
    private readonly ImmediateMesh _lines = new();
    private readonly MeshInstance3D _overlay;
    private readonly StandardMaterial3D _material = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        VertexColorUseAsAlbedo = true,
        NoDepthTest = true,
    };

    internal RangeRayOverlay(Node3D robot)
    {
        _overlay = new MeshInstance3D
        {
            Name = "RangeRayOverlay",
            Mesh = _lines,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        robot.AddChild(_overlay);
    }

    internal void SetVisible(bool visible) => _overlay.Visible = visible;

    internal void Update(IReadOnlyList<SensorConfiguration> configurations)
    {
        _lines.ClearSurfaces();
        foreach (var configuration in configurations)
        {
            if (configuration is not DistanceConfiguration { Enabled: true } distance)
            {
                continue;
            }

            Vector3 start = ArenaSensorSources.ToGodot(distance.Position);
            Vector3 direction = ArenaSensorSources.LocalDirection(distance);
            Vector3 end = start + direction * (float)distance.Range;
            Vector3 crossAxis = Mathf.Abs(direction.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up;
            Vector3 side = direction.Cross(crossAxis).Normalized();
            Vector3 normal = direction.Cross(side).Normalized();
            float arrowSize = Mathf.Min(0.13f, (float)distance.Range * 0.2f);
            Vector3 arrowCenter = end - direction * arrowSize * 2f;

            _lines.SurfaceBegin(Mesh.PrimitiveType.Lines, _material);
            _lines.SurfaceSetColor(distance.Id == "distance.rear" ? new Color("#ffce79") : new Color("#82e9da"));
            AddLine(start, end);
            AddLine(start - side * 0.07f, start + side * 0.07f);
            AddLine(start - normal * 0.07f, start + normal * 0.07f);
            AddLine(arrowCenter - side * arrowSize, end);
            AddLine(arrowCenter + side * arrowSize, end);
            _lines.SurfaceEnd();
        }
    }

    private void AddLine(Vector3 from, Vector3 to)
    {
        _lines.SurfaceAddVertex(from);
        _lines.SurfaceAddVertex(to);
    }
}

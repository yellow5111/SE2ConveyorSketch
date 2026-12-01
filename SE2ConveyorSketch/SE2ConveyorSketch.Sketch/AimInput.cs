using System;
using System.Collections.Generic;

namespace SE2ConveyorSketch.Sketch;

public sealed class AimInput
{
	public Vec3 RayOrigin;

	public Vec3 RayDir;

	public PortRef? AimedFreePort;

	public Func<Vec3, Vec2?> ToScreen = (Vec3 _) => (Vec2?)null;

	public Vec2 Crosshair;

	public IReadOnlyList<PortRef> GridFreePorts = Array.Empty<PortRef>();

	public Func<Vec3, Vec3, float, float>? TerrainFreeLength;

	public bool NewRouteModifier;
}

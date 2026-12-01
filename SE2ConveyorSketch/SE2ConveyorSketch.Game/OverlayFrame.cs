using System;
using Keen.VRage.Library.Mathematics;

namespace SE2ConveyorSketch.Game;

internal sealed record OverlayFrame(ScreenSeg[] Segments, ScreenMark[] Markers, string Hint, string Dynamic, Vector3D CamPos = default(Vector3D), Vector3 CamFwd = default(Vector3))
{
	public static OverlayFrame Empty(string hint = "")
	{
		return new OverlayFrame(Array.Empty<ScreenSeg>(), Array.Empty<ScreenMark>(), hint, "");
	}
}

using System.Collections.Generic;

namespace SE2ConveyorSketch.Sketch;

public sealed class SketchView
{
	public readonly List<ViewSegment> Segments = new List<ViewSegment>();

	public readonly List<ViewMarker> Markers = new List<ViewMarker>();

	public readonly List<PortRef> AlignedPorts = new List<PortRef>();

	public int HoverPieceIndex = -1;

	public string Status = "";
}

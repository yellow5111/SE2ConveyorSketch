using System.Collections.Generic;

namespace SE2ConveyorSketch.Sketch;

internal sealed class RouteState
{
	public readonly List<RouteNode> Nodes = new List<RouteNode>();

	public readonly List<RouteLeg> Legs = new List<RouteLeg>();

	public readonly List<int> Roots = new List<int>();

	public int? Tip;

	public RouteState Copy()
	{
		RouteState routeState = new RouteState();
		routeState.Tip = Tip;
		routeState.Nodes.AddRange(Nodes);
		routeState.Legs.AddRange(Legs);
		routeState.Roots.AddRange(Roots);
		return routeState;
	}
}

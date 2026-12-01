using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using SE2ConveyorSketch.Sketch;

namespace SE2ConveyorSketch.Game;

internal sealed class AimResult
{
	public required CubeGridComponent Grid;

	public required ViewFrame View;

	public required AimInput Input;

	public bool HitBlock;
}

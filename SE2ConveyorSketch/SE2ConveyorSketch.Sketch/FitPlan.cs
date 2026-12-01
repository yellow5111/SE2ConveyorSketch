using System;
using System.Collections.Generic;

namespace SE2ConveyorSketch.Sketch;

internal sealed class FitPlan
{
	public readonly FitResult Result = new FitResult();

	public readonly HashSet<int> BadLegs = new HashSet<int>();

	public PipeSize[] Sizes = Array.Empty<PipeSize>();

	public int[][] PieceLegs = Array.Empty<int[]>();

	public int[] PieceNodes = Array.Empty<int>();
}

using System.Collections.Generic;

namespace SE2ConveyorSketch.Sketch;

public sealed class FitResult
{
	public readonly List<PlannedPiece> Pieces = new List<PlannedPiece>();

	public readonly List<string> Problems = new List<string>();

	public bool Ok
	{
		get
		{
			if (Problems.Count == 0)
			{
				return Pieces.Count > 0;
			}
			return false;
		}
	}
}

namespace SE2ConveyorSketch.Sketch;

public enum ClickOutcome
{
	Ignored,
	Started,
	LegCommitted,
	BranchStarted,
	EndedAtPort,
	Rejected,
	JoinedRoute
}

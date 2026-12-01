using System;
using System.Collections.Generic;

namespace SE2ConveyorSketch.Sketch;

public sealed record PieceDef(string Name, Guid Composite, Int3 BoxMin, Int3 BoxMax, IReadOnlyList<PiecePort> Ports);

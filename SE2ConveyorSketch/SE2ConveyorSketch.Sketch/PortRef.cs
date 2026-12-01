namespace SE2ConveyorSketch.Sketch;

public sealed record PortRef(long BlockKey, string PortName, Vec3 Centre, Int3 Facing, PipeSize Size);

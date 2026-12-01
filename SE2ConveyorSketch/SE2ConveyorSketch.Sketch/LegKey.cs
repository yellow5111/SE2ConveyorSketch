namespace SE2ConveyorSketch.Sketch;

internal readonly record struct LegKey(Vec3 A, Vec3 B, PipeSize Size, float ReachA, float ReachB, PipeSize NodeA, PipeSize NodeB);

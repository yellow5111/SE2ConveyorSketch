using SE2ConveyorSketch.Sketch;

namespace SE2ConveyorSketch.Game;

internal readonly record struct ScreenSeg(float X1, float Y1, float X2, float Y2, SegmentStyle Style);

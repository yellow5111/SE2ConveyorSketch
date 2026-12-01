namespace SE2ConveyorSketch.Sketch;

public readonly record struct Rot3(Int3 XTo, Int3 YTo, Int3 ZTo)
{
	public static readonly Rot3 Identity = new Rot3(new Int3(1, 0, 0), new Int3(0, 1, 0), new Int3(0, 0, 1));

	public Int3 Apply(Int3 v)
	{
		return XTo * v.X + YTo * v.Y + ZTo * v.Z;
	}

	public Vec3 Apply(Vec3 v)
	{
		return XTo.ToVec3() * v.X + YTo.ToVec3() * v.Y + ZTo.ToVec3() * v.Z;
	}
}

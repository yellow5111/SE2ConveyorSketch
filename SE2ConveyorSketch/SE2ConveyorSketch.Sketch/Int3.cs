namespace SE2ConveyorSketch.Sketch;

public readonly record struct Int3(int X, int Y, int Z)
{
	public static readonly Int3 Zero = new Int3(0, 0, 0);

	public static Int3 operator +(Int3 a, Int3 b)
	{
		return new Int3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
	}

	public static Int3 operator -(Int3 a, Int3 b)
	{
		return new Int3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
	}

	public static Int3 operator -(Int3 a)
	{
		return new Int3(-a.X, -a.Y, -a.Z);
	}

	public static Int3 operator *(Int3 a, int k)
	{
		return new Int3(a.X * k, a.Y * k, a.Z * k);
	}

	public int Dot(Int3 b)
	{
		return X * b.X + Y * b.Y + Z * b.Z;
	}

	public Vec3 ToVec3()
	{
		return new Vec3(X, Y, Z);
	}

	public override string ToString()
	{
		return $"({X},{Y},{Z})";
	}
}

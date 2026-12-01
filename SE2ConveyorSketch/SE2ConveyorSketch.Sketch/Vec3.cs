using System;

namespace SE2ConveyorSketch.Sketch;

public readonly record struct Vec3(float X, float Y, float Z)
{
	public float Length => MathF.Sqrt(Dot(this));

	public static Vec3 operator +(Vec3 a, Vec3 b)
	{
		return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
	}

	public static Vec3 operator -(Vec3 a, Vec3 b)
	{
		return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
	}

	public static Vec3 operator *(Vec3 a, float k)
	{
		return new Vec3(a.X * k, a.Y * k, a.Z * k);
	}

	public float Dot(Vec3 b)
	{
		return X * b.X + Y * b.Y + Z * b.Z;
	}

	public override string ToString()
	{
		return $"({X:0.##},{Y:0.##},{Z:0.##})";
	}
}

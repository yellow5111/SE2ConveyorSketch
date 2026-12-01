using System;
using System.Collections.Generic;
using System.Linq;

namespace SE2ConveyorSketch.Sketch;

internal static class Geometry
{
	public static readonly Int3[] Axes = new Int3[6]
	{
		new Int3(1, 0, 0),
		new Int3(-1, 0, 0),
		new Int3(0, 1, 0),
		new Int3(0, -1, 0),
		new Int3(0, 0, 1),
		new Int3(0, 0, -1)
	};

	public static readonly int[][] AxisOrders = new int[6][]
	{
		new int[3] { 0, 1, 2 },
		new int[3] { 0, 2, 1 },
		new int[3] { 1, 0, 2 },
		new int[3] { 1, 2, 0 },
		new int[3] { 2, 0, 1 },
		new int[3] { 2, 1, 0 }
	};

	public static readonly Rot3[] Rotations = (from x in Axes
		from y in Axes
		where x.Dot(y) == 0
		select new Rot3(x, y, Cross(x, y))).ToArray();

	private static Int3 Cross(Int3 a, Int3 b)
	{
		return new Int3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
	}

	public static bool Near(Vec3 a, Vec3 b)
	{
		return (a - b).Length < 0.01f;
	}

	public static float Component(Vec3 v, int axis)
	{
		return axis switch
		{
			1 => v.Y, 
			0 => v.X, 
			_ => v.Z, 
		};
	}

	public static Int3 Direction(Vec3 v)
	{
		if (!(MathF.Abs(v.X) > 0.01f))
		{
			if (!(MathF.Abs(v.Y) > 0.01f))
			{
				return new Int3(0, 0, Math.Sign(v.Z));
			}
			return new Int3(0, Math.Sign(v.Y), 0);
		}
		return new Int3(Math.Sign(v.X), 0, 0);
	}

	public static bool AxisAligned(Vec3 v)
	{
		return new float[3] { v.X, v.Y, v.Z }.Count((float c) => MathF.Abs(c) > 0.01f) == 1;
	}

	public static bool OnSegment(Vec3 p, Vec3 a, Vec3 b)
	{
		return MathF.Abs((p - a).Length + (b - p).Length - (b - a).Length) < 0.01f;
	}

	public static bool Integer(Vec3 v, out Int3 i)
	{
		i = new Int3((int)MathF.Round(v.X), (int)MathF.Round(v.Y), (int)MathF.Round(v.Z));
		return Near(v, i.ToVec3());
	}

	public static IEnumerable<Int3> Cells(PlannedPiece p)
	{
		for (int x = p.Def.BoxMin.X; x <= p.Def.BoxMax.X; x++)
		{
			for (int y = p.Def.BoxMin.Y; y <= p.Def.BoxMax.Y; y++)
			{
				for (int z = p.Def.BoxMin.Z; z <= p.Def.BoxMax.Z; z++)
				{
					yield return p.Rotation.Apply(new Int3(x, y, z)) + p.Origin;
				}
			}
		}
	}

	public static (Int3 Min, Int3 Max) Box(PlannedPiece p)
	{
		Int3 @int = p.Rotation.Apply(p.Def.BoxMin) + p.Origin;
		Int3 int2 = p.Rotation.Apply(p.Def.BoxMax) + p.Origin;
		return (Min: new Int3(Math.Min(@int.X, int2.X), Math.Min(@int.Y, int2.Y), Math.Min(@int.Z, int2.Z)), Max: new Int3(Math.Max(@int.X, int2.X), Math.Max(@int.Y, int2.Y), Math.Max(@int.Z, int2.Z)));
	}

	public static bool Overlap((Int3 Min, Int3 Max) a, (Int3 Min, Int3 Max) b)
	{
		if (a.Min.X <= b.Max.X && b.Min.X <= a.Max.X && a.Min.Y <= b.Max.Y && b.Min.Y <= a.Max.Y && a.Min.Z <= b.Max.Z)
		{
			return b.Min.Z <= a.Max.Z;
		}
		return false;
	}

	public static Vec3 Centre(PlannedPiece p, PiecePort port)
	{
		return p.Rotation.Apply(port.LocalCentre) + p.Origin.ToVec3();
	}

	public static string DirectionName(Int3 d)
	{
		if (d.Y <= 0)
		{
			if (d.Y >= 0)
			{
				if (d.X <= 0)
				{
					if (d.X >= 0)
					{
						if (d.Z <= 0)
						{
							return "-Z";
						}
						return "+Z";
					}
					return "-X";
				}
				return "+X";
			}
			return "down";
		}
		return "up";
	}
}

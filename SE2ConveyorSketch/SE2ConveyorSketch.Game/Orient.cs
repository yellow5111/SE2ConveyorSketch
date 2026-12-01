using System;
using System.Collections.Generic;
using Keen.VRage.Library.Mathematics;
using SE2ConveyorSketch.Sketch;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class Orient
{
	private static Dictionary<Rot3, IntegerOrientation>? _map;

	public static Rot3 ToRot3(IntegerOrientation o)
	{
		MatrixI m = new MatrixI(o);
		Vector3I origin = Vector3I.Transform(Vector3I.Zero, in m);
		return new Rot3(Image(new Vector3I(1, 0, 0)), Image(new Vector3I(0, 1, 0)), Image(new Vector3I(0, 0, 1)));
		Int3 Image(Vector3I unit)
		{
			Vector3I vector3I = Vector3I.Transform(unit, in m) - origin;
			return new Int3(vector3I.X, vector3I.Y, vector3I.Z);
		}
	}

	public static IEnumerable<IntegerOrientation> All()
	{
		Base6Directions.Direction[] dirs = (Base6Directions.Direction[])Enum.GetValues(typeof(Base6Directions.Direction));
		Base6Directions.Direction[] array = dirs;
		foreach (Base6Directions.Direction f in array)
		{
			Base6Directions.Direction[] array2 = dirs;
			foreach (Base6Directions.Direction direction in array2)
			{
				Vector3I vector3I = (Vector3I)f.GetVector();
				Vector3I vector3I2 = (Vector3I)direction.GetVector();
				if (!(vector3I2 == vector3I) && !(vector3I2 == -vector3I))
				{
					yield return new IntegerOrientation(f, direction);
				}
			}
		}
	}

	public static bool TryGet(Rot3 r, out IntegerOrientation o)
	{
		EnsureMap();
		return _map.TryGetValue(r, out o);
	}

	private static void EnsureMap()
	{
		if (_map != null)
		{
			return;
		}
		Dictionary<Rot3, IntegerOrientation> dictionary = new Dictionary<Rot3, IntegerOrientation>();
		foreach (IntegerOrientation item in All())
		{
			dictionary[ToRot3(item)] = item;
		}
		_map = dictionary;
		int[][] array = new int[6][]
		{
			new int[3] { 0, 1, 2 },
			new int[3] { 0, 2, 1 },
			new int[3] { 1, 0, 2 },
			new int[3] { 1, 2, 0 },
			new int[3] { 2, 0, 1 },
			new int[3] { 2, 1, 0 }
		};
		int num = 0;
		int num2 = 0;
		int[][] array2 = array;
		foreach (int[] array3 in array2)
		{
			for (int j = 0; j < 8; j++)
			{
				int num3 = (((j & 1) == 0) ? 1 : (-1));
				int num4 = (((j & 2) == 0) ? 1 : (-1));
				int num5 = (((j & 4) == 0) ? 1 : (-1));
				Rot3 rot = new Rot3(Axis(array3[0], num3), Axis(array3[1], num4), Axis(array3[2], num5));
				int num6 = ((array3[0] > array3[1]) ? 1 : 0) + ((array3[0] > array3[2]) ? 1 : 0) + ((array3[1] > array3[2]) ? 1 : 0);
				if (num3 * num4 * num5 * ((num6 % 2 == 0) ? 1 : (-1)) == 1)
				{
					num++;
					if (!dictionary.ContainsKey(rot))
					{
						num2++;
						Log.Write($"ERROR: Rot3 {rot} has no matching game IntegerOrientation.");
					}
				}
			}
		}
		Log.Write($"Rot3 map: {dictionary.Count} game orientations, {num} proper rotations expected, {num2} unmatched.");
		static Int3 Axis(int num7, int sign)
		{
			return num7 switch
			{
				1 => new Int3(0, sign, 0), 
				0 => new Int3(sign, 0, 0), 
				_ => new Int3(0, 0, sign), 
			};
		}
	}
}

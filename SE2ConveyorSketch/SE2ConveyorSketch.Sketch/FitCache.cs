using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace SE2ConveyorSketch.Sketch;

internal sealed class FitCache
{
	private sealed class PieceKeys : IEqualityComparer<(PieceDef, Rot3, Int3)>
	{
		public bool Equals((PieceDef, Rot3, Int3) a, (PieceDef, Rot3, Int3) b)
		{
			if ((object)a.Item1 == b.Item1 && a.Item2 == b.Item2)
			{
				return a.Item3 == b.Item3;
			}
			return false;
		}

		public int GetHashCode((PieceDef, Rot3, Int3) k)
		{
			return HashCode.Combine(RuntimeHelpers.GetHashCode(k.Item1), k.Item2, k.Item3);
		}
	}

	private struct Sweep
	{
		public int Scanned;

		public bool Found;

		public float Hit;
	}

	private readonly Func<Int3, bool> source;

	private readonly Dictionary<Int3, bool> cells = new Dictionary<Int3, bool>();

	private readonly Dictionary<(PieceDef, Rot3, Int3), (Int3? Blocked, int Generation)> pieces = new Dictionary<(PieceDef, Rot3, Int3), (Int3?, int)>(new PieceKeys());

	private readonly Dictionary<(Vec3, Int3), Sweep> sweeps = new Dictionary<(Vec3, Int3), Sweep>();

	private readonly Dictionary<LegKey, PlannedPiece[]> legs = new Dictionary<LegKey, PlannedPiece[]>();

	private readonly Dictionary<LegKey, string> legFailures = new Dictionary<LegKey, string>();

	private readonly Dictionary<string, FitPlan> attempts = new Dictionary<string, FitPlan>();

	private long deadline = long.MaxValue;

	private int progress;

	private int generation;

	public FitCache(Func<Int3, bool> occupied)
	{
		source = occupied;
	}

	public void Limit(double? milliseconds)
	{
		progress = 0;
		long num;
		if (milliseconds.HasValue)
		{
			double valueOrDefault = milliseconds.GetValueOrDefault();
			if (valueOrDefault > 0.0)
			{
				num = Stopwatch.GetTimestamp() + (long)((double)Stopwatch.Frequency * valueOrDefault / 1000.0);
				goto IL_0049;
			}
		}
		num = long.MaxValue;
		goto IL_0049;
		IL_0049:
		deadline = num;
	}

	public void Checkpoint()
	{
		if (progress > 0 && deadline != long.MaxValue && Stopwatch.GetTimestamp() >= deadline)
		{
			throw new OutOfBudget();
		}
	}

	public void Progressed()
	{
		progress++;
	}

	public void NewRoute()
	{
		cells.Clear();
		sweeps.Clear();
	}

	public bool TryGetLeg(LegKey key, out PlannedPiece[] pieces)
	{
		return legs.TryGetValue(key, out pieces);
	}

	public void StoreLeg(LegKey key, PlannedPiece[] pieces)
	{
		legs[key] = pieces;
		progress++;
	}

	public bool TryGetLegFailure(LegKey key, out string message)
	{
		return legFailures.TryGetValue(key, out message);
	}

	public void StoreLegFailure(LegKey key, string message)
	{
		legFailures[key] = message;
		progress++;
	}

	public bool TryGetAttempt(string key, out FitPlan plan)
	{
		return attempts.TryGetValue(key, out plan);
	}

	public void StoreAttempt(string key, FitPlan plan)
	{
		if (attempts.Count >= 48)
		{
			attempts.Clear();
		}
		attempts[key] = plan;
		progress++;
	}

	public void Expire()
	{
		NewRoute();
		legs.Clear();
		legFailures.Clear();
		attempts.Clear();
		generation++;
	}

	public void Reset()
	{
		cells.Clear();
		pieces.Clear();
		sweeps.Clear();
		legs.Clear();
		legFailures.Clear();
		attempts.Clear();
	}

	public bool Occupied(Int3 cell)
	{
		if (cells.TryGetValue(cell, out var value))
		{
			return value;
		}
		Checkpoint();
		progress++;
		return cells[cell] = source(cell);
	}

	public Int3? FirstBlocked(PlannedPiece p)
	{
		(PieceDef, Rot3, Int3) key = (p.Def, p.Rotation, p.Origin);
		if (pieces.TryGetValue(key, out (Int3?, int) value) && value.Item2 == generation)
		{
			return value.Item1;
		}
		using (Prof.Section("cache.scanPiece"))
		{
			Int3? @int = null;
			foreach (Int3 item in Geometry.Cells(p))
			{
				if (Occupied(item))
				{
					@int = item;
					break;
				}
			}
			pieces[key] = (@int, generation);
			progress++;
			return @int;
		}
	}

	public float FreeLength(Vec3 start, Int3 axis, float max)
	{
		sweeps.TryGetValue((start, axis), out var value);
		if (value.Found)
		{
			if (!(value.Hit >= max))
			{
				return value.Hit;
			}
			return max;
		}
		int num = ((axis.X == 0) ? ((axis.Y != 0) ? 1 : 2) : 0);
		int axis2 = (num + 1) % 3;
		int axis3 = (num + 2) % 3;
		int num2 = axis.X + axis.Y + axis.Z;
		float num3 = Geometry.Component(start, num);
		int num4 = ((num2 > 0) ? ((int)MathF.Floor(num3 + 0.5f)) : ((int)MathF.Ceiling(num3 - 0.5f)));
		int num5 = (int)MathF.Floor(Geometry.Component(start, axis2) - 0.5f);
		int num6 = (int)MathF.Floor(Geometry.Component(start, axis3) - 0.5f);
		int num7 = value.Scanned;
		try
		{
			int num8 = num4 + num2 * num7;
			while (true)
			{
				float num9 = Math.Max(0f, ((float)num8 - (float)num2 * 0.5f - num3) * (float)num2);
				if (num9 >= max)
				{
					break;
				}
				for (int i = 0; i < 2; i++)
				{
					for (int j = 0; j < 2; j++)
					{
						if (Occupied(num switch
						{
							1 => new Int3(num6 + j, num8, num5 + i), 
							0 => new Int3(num8, num5 + i, num6 + j), 
							_ => new Int3(num5 + i, num6 + j, num8), 
						}))
						{
							value.Found = true;
							value.Hit = num9;
							return num9;
						}
					}
				}
				num8 += num2;
				num7++;
			}
			return max;
		}
		finally
		{
			value.Scanned = num7;
			sweeps[(start, axis)] = value;
		}
	}
}

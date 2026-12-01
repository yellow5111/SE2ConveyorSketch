using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SE2ConveyorSketch.Sketch;

internal static class Prof
{
	public readonly struct Scope(string name) : IDisposable
	{
		private readonly string? name = name;

		private readonly long start = Stopwatch.GetTimestamp();

		public void Dispose()
		{
			if (name != null)
			{
				Totals.TryGetValue(name, out (long, int) value);
				Totals[name] = (value.Item1 + Stopwatch.GetTimestamp() - start, value.Item2 + 1);
			}
		}
	}

	public static bool Enabled;

	public static readonly Dictionary<string, (long Ticks, int Count)> Totals = new Dictionary<string, (long, int)>();

	public static Scope Section(string name)
	{
		if (!Enabled)
		{
			return default;
		}
		return new Scope(name);
	}
}

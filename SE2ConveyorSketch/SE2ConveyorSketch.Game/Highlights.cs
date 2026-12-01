using System;
using System.Collections.Generic;
using System.Linq;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.DCS.Components;
using Keen.VRage.Game.Client.Render;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Data;
using SE2ConveyorSketch.Sketch;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class Highlights
{
	private sealed record Entry(IDisposable? Handle, string Name);

	private static readonly Dictionary<long, Entry> Active = new Dictionary<long, Entry>();

	private static readonly List<long> Gone = new List<long>();

	private static bool _firstLogged;

	public static bool Any => Active.Count > 0;

	public static string Names()
	{
		if (Active.Count == 0)
		{
			return "";
		}
		List<string> list = (from e in Active.Values
			select e.Name into n
			where n.Length > 0
			select n).Distinct().Take(3).ToList();
		if (list.Count != 0)
		{
			return string.Join(", ", list);
		}
		return "a block";
	}

	public static void Sync(CubeGridComponent grid, IReadOnlyList<PortRef> aligned)
	{
		if (aligned.Count == 0)
		{
			ClearAll();
			return;
		}
		Gone.Clear();
		foreach (long key in Active.Keys)
		{
			if (!aligned.Any((PortRef p) => p.BlockKey == key))
			{
				Gone.Add(key);
			}
		}
		foreach (long item in Gone)
		{
			try
			{
				Active[item].Handle?.Dispose();
			}
			catch
			{
			}
			Active.Remove(item);
		}
		foreach (PortRef item2 in aligned)
		{
			if (Active.ContainsKey(item2.BlockKey))
			{
				continue;
			}
			Entry value = new Entry(null, "");
			try
			{
				Entity block = grid.GetBlock(Aim.CellOfKey(item2.BlockKey));
				string text = block?.TryGet<CubeBlockComponent>()?.Definition?.UIData?.Name.ToString() ?? "";
				IDisposable disposable = null;
				if (block != null)
				{
					HighlightProperties properties = new HighlightProperties(new ColorSRGB(180, 140, 255), 0f);
					disposable = block.SingleOrDefault<IHighlightable>()?.AddHighlight(properties, null);
				}
				value = new Entry(disposable, text);
				try
				{
					if (!_firstLogged)
					{
						_firstLogged = true;
						Log.Write($"Highlight: first aligned block \"{text}\" (handle {((disposable != null) ? "ok" : "none")}).");
					}
				}
				catch
				{
					try
					{
						disposable?.Dispose();
					}
					catch
					{
					}
					throw;
				}
			}
			catch (Exception ex)
			{
				Tool.Once("highlight-fail", "Highlight failed: " + ex.Message);
			}
			Active[item2.BlockKey] = value;
		}
	}

	public static void ClearAll()
	{
		if (Active.Count == 0)
		{
			return;
		}
		foreach (Entry value in Active.Values)
		{
			try
			{
				value.Handle?.Dispose();
			}
			catch
			{
			}
		}
		Active.Clear();
	}
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace SE2ConveyorSketch.Sketch;

internal sealed class Forest
{
	public int[] NodeTree = Array.Empty<int>();

	public int[] LegTree = Array.Empty<int>();

	public int[] LegNo = Array.Empty<int>();

	public int[] RootNode = Array.Empty<int>();

	public int Components;

	public int Trees => RootNode.Length;

	public static Forest Analyze(RouteState r)
	{
		int[] array;
		if (r.Roots.Count > 0)
		{
			array = r.Roots.ToArray();
		}
		else
		{
			array = ((r.Nodes.Count > 0) ? new int[1] : Array.Empty<int>());
		}
		Forest forest = new Forest
		{
			RootNode = array,
			NodeTree = Enumerable.Repeat(-1, r.Nodes.Count).ToArray(),
			LegTree = Enumerable.Repeat(-1, r.Legs.Count).ToArray(),
			LegNo = new int[r.Legs.Count]
		};
		for (int i = 0; i < array.Length; i++)
		{
			if (forest.NodeTree[array[i]] != -1)
			{
				continue;
			}
			forest.Components++;
			Queue<int> queue = new Queue<int>();
			forest.NodeTree[array[i]] = i;
			queue.Enqueue(array[i]);
			while (queue.Count > 0)
			{
				int num = queue.Dequeue();
				for (int j = 0; j < r.Legs.Count; j++)
				{
					RouteLeg routeLeg = r.Legs[j];
					if (routeLeg.A == num || routeLeg.B == num)
					{
						forest.LegTree[j] = i;
						int num2 = ((routeLeg.A == num) ? routeLeg.B : routeLeg.A);
						if (forest.NodeTree[num2] == -1)
						{
							forest.NodeTree[num2] = i;
							queue.Enqueue(num2);
						}
					}
				}
			}
		}
		int[] array2 = new int[array.Length];
		for (int k = 0; k < r.Legs.Count; k++)
		{
			if (forest.LegTree[k] >= 0)
			{
				forest.LegNo[k] = ++array2[forest.LegTree[k]];
			}
		}
		return forest;
	}

	public PipeSize RootSize(RouteState r, int leg)
	{
		if (r.Legs[leg].Owner < 0 || r.Legs[leg].Owner >= r.Nodes.Count)
		{
			if (f(leg) < 0)
			{
				return PipeSize.Small;
			}
			return r.Nodes[RootNode[LegTree[leg]]].Port?.Size ?? PipeSize.Small;
		}
		return r.Nodes[r.Legs[leg].Owner].Port?.Size ?? PipeSize.Small;
	}

	private int f(int leg)
	{
		return LegTree[leg];
	}
}

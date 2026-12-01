using System;
using System.Collections.Generic;
using System.Diagnostics;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;
using SE2ConveyorSketch.Sketch;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class GridPorts
{
	private const double FrameBudgetMs = 4.0;

	private const long RefreshMs = 1000L;

	private static CubeGridComponent? _grid;

	private static IReadOnlyList<PortRef> _published = Array.Empty<PortRef>();

	private static List<ConveyorComponent>? _work;

	private static List<PortRef>? _building;

	private static ConveyorSystemConfiguration? _config;

	private static int _cursor;

	private static int _generation;

	private static long _nextStart;

	private static double _workMs;

	private static bool _logged;

	private static List<ConveyorComponent>? _blockList;

	private static long _blockListAt;

	private static double _listMs;

	private const long BlockListMaxAgeMs = 5000L;

	public static void Reset()
	{
		_grid = null;
		_published = Array.Empty<PortRef>();
		_work = null;
		_building = null;
		_blockList = null;
		_cursor = 0;
		_nextStart = 0L;
	}

	public static IReadOnlyList<PortRef> Get(CubeGridComponent grid)
	{
		long tickCount = Environment.TickCount64;
		if (grid != _grid)
		{
			Reset();
			_grid = grid;
			_generation = Placer.Generation;
		}
		if (_generation != Placer.Generation)
		{
			_generation = Placer.Generation;
			_work = null;
			_blockList = null;
			_nextStart = 0L;
		}
		if (_work == null && tickCount >= _nextStart)
		{
			try
			{
				if (_config == null)
				{
					_config = Singleton<DefinitionManager>.Instance.GetConfiguration<ConveyorSystemConfiguration>();
				}
				_listMs = 0.0;
				if (_blockList == null || tickCount - _blockListAt > 5000)
				{
					long timestamp = Stopwatch.GetTimestamp();
					List<ConveyorComponent> list = new List<ConveyorComponent>();
					grid.VisitAllBlocksWithComponent((ConveyorComponent c) =>
					{
						list.Add(c);
					}, includeSubgrids: false);
					_blockList = list;
					_blockListAt = tickCount;
					_listMs = (double)(Stopwatch.GetTimestamp() - timestamp) * 1000.0 / (double)Stopwatch.Frequency;
				}
				_building = new List<PortRef>((_work = _blockList).Count * 2);
				_cursor = 0;
				_workMs = _listMs;
			}
			catch (Exception ex)
			{
				Tool.Once("gridports-start", "Grid port scan failed to start: " + ex.Message);
				_nextStart = tickCount + 1000;
				return _published;
			}
		}
		if (_work != null)
		{
			long timestamp2 = Stopwatch.GetTimestamp();
			while (_cursor < _work.Count)
			{
				try
				{
					Aim.AppendFreePorts(grid, _work[_cursor], _config, _building);
				}
				catch (Exception ex2)
				{
					Tool.Once("gridports-block", "Grid port scan skipped a block: " + ex2.Message);
				}
				_cursor++;
				if ((double)(Stopwatch.GetTimestamp() - timestamp2) * 1000.0 / (double)Stopwatch.Frequency > 4.0)
				{
					break;
				}
			}
			_workMs += (double)(Stopwatch.GetTimestamp() - timestamp2) * 1000.0 / (double)Stopwatch.Frequency;
			if (_cursor >= _work.Count)
			{
				_published = _building;
				if (!_logged)
				{
					_logged = true;
					Log.Write($"Grid free ports: {_published.Count} ports from {_work.Count} conveyor blocks, scan took {_workMs:0.0} ms of engine time.");
				}
				_work = null;
				_building = null;
				_nextStart = Environment.TickCount64 + 1000;
			}
		}
		return _published;
	}
}

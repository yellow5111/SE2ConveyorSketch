using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Keen.Game2.Client.GameSystems.BlockPlacement.BlockPlacer;
using Keen.Game2.Simulation.GameSystems.BlockPlacement;
using Keen.Game2.Simulation.GameSystems.BlockPlacement.Projections;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Definitions;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Definitions;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Threading;
using Keen.VRage.Library.Utils;
using Keen.VRage.Multiplayer.NetworkStories;
using SE2ConveyorSketch.Sketch;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class Placer
{
	private sealed record Job(PlannedPiece Piece, int Index);

	private static readonly Queue<Job> Queue = new Queue<Job>();

	private static CubeGridComponent? _grid;

	private static int _total;

	private static int _built;

	private static int _failed;

	private static volatile bool _cancel;

	private static bool _creative;

	private static (Job Job, Task<BlockPlacerNetworkStories.PlacementResult?> Task, Stopwatch Age, bool Projected)? _pending;

	private static ProjectionSourceComponent? _projection;

	private static MethodInfo? _placeOnGrid;

	private static MethodInfo? _placeOnProjection;

	private static BlockPlacerEntityComponentDefinition? _placerDef;

	private static readonly TimeSpan PendingTimeout = TimeSpan.FromSeconds(8L);

	public static int Generation;

	public static bool Busy
	{
		get
		{
			if (Queue.Count <= 0)
			{
				return _pending.HasValue;
			}
			return true;
		}
	}

	internal static void Declare(Feature f)
	{
		_placeOnGrid = f.NeedMethod(typeof(BlockPlacerNetworkStories), "PlaceOnGrid") as MethodInfo;
		_placeOnProjection = f.NeedMethod(typeof(BlockPlacerNetworkStories), "PlaceOnProjection") as MethodInfo;
		f.Need("PlaceOnGrid takes (grid, bundle, volumes, supports)", () => Accepts(_placeOnGrid, typeof(CubeGridComponent)));
		f.Need("PlaceOnProjection takes (projection, bundle, volumes, supports)", () => Accepts(_placeOnProjection, typeof(ProjectionSourceComponent)));
	}

	private static bool Accepts(MethodInfo? story, Type target)
	{
		if (story == null)
		{
			return true;
		}
		ParameterInfo[] parameters = story.GetParameters();
		if (parameters.Length == 4 && ConvertsFrom(parameters[0].ParameterType, target) && ConvertsFrom(parameters[1].ParameterType, typeof(EntityBundle)) && parameters[2].ParameterType == typeof(BlockPlacerNetworkStories.VolumePlacementArgs[]))
		{
			return story.ReturnType == typeof(NetworkStory<BlockPlacerNetworkStories.PlacementResult?>);
		}
		return false;
	}

	private static bool ConvertsFrom(Type parameter, Type value)
	{
		if (!parameter.IsAssignableFrom(value))
		{
			return ImplicitFrom(parameter, value) != null;
		}
		return true;
	}

	private static MethodInfo? ImplicitFrom(Type parameter, Type value)
	{
		return parameter.GetMethods(BindingFlags.Static | BindingFlags.Public).FirstOrDefault((MethodInfo m) =>
		{
			if (m.Name == "op_Implicit" && m.ReturnType == parameter)
			{
				ParameterInfo[] parameters = m.GetParameters();
				if (parameters != null && parameters.Length == 1)
				{
					return parameters[0].ParameterType.IsAssignableFrom(value);
				}
			}
			return false;
		});
	}

	private static object? Arg(object value, Type parameter, Type declared)
	{
		if (parameter.IsInstanceOfType(value))
		{
			return value;
		}
		return (ImplicitFrom(parameter, declared) ?? throw new InvalidOperationException("can't pass " + declared.Name + " as " + parameter.Name)).Invoke(null, new object[1] { value });
	}

	private static Task<BlockPlacerNetworkStories.PlacementResult?> CallStory(MethodInfo story, object target, Type targetType, EntityBundle bundle, BlockPlacerNetworkStories.VolumePlacementArgs[] volumes)
	{
		ParameterInfo[] parameters = story.GetParameters();
		object obj = (parameters[3].ParameterType.IsValueType ? Activator.CreateInstance(parameters[3].ParameterType) : null);
		object obj2;
		try
		{
			obj2 = story.Invoke(null, new object[4]
			{
				Arg(target, parameters[0].ParameterType, targetType),
				Arg(bundle, parameters[1].ParameterType, typeof(EntityBundle)),
				volumes,
				obj
			});
		}
		catch (TargetInvocationException ex) when (ex.InnerException != null)
		{
			ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
			throw;
		}
		return ((NetworkStory<BlockPlacerNetworkStories.PlacementResult?>)obj2).Task;
	}

	public static void Enqueue(CubeGridComponent clientGrid, IReadOnlyList<PlannedPiece> pieces)
	{
		if (Queue.Count == 0 && !_pending.HasValue)
		{
			_total = (_built = (_failed = 0));
			_projection = null;
			_creative = false;
		}
		_grid = clientGrid;
		_cancel = false;
		foreach (PlannedPiece piece in pieces)
		{
			Queue.Enqueue(new Job(piece, _total++));
		}
		Log.Write($"Build: queued {pieces.Count} pieces ({Queue.Count} waiting).");
	}

	public static void Cancel()
	{
		_cancel = true;
	}

	public static void Step()
	{
		if (_cancel)
		{
			_cancel = false;
			if (Queue.Count > 0 || _pending.HasValue)
			{
				Log.Write($"Build: cancelled with {Queue.Count} pieces unplaced.");
			}
			Queue.Clear();
			_pending = null;
		}
		if ((Queue.Count == 0 && !_pending.HasValue) || (_pending.HasValue && !Poll()))
		{
			return;
		}
		if (Queue.Count > 0 && !_pending.HasValue && _grid != null)
		{
			Job job = Queue.Dequeue();
			try
			{
				if (!TryPlace(_grid, job))
				{
					_failed++;
					Log.Write($"Build: piece {job.Index + 1}/{_total} {job.Piece.Def.Name} FAILED to start (see above).");
				}
			}
			catch (Exception value)
			{
				_failed++;
				Log.Write($"Build: piece {job.Index + 1}/{_total} {job.Piece.Def.Name} threw: {value}");
			}
		}
		if (Queue.Count == 0 && !_pending.HasValue)
		{
			Generation++;
			Log.Write($"Build: finished - {_built} of {_total} pieces built, {_failed} failed.");
		}
	}

	private static bool Poll()
	{
		(Job Job, Task<BlockPlacerNetworkStories.PlacementResult?> Task, Stopwatch Age, bool Projected) value = _pending.Value;
		Job item = value.Job;
		Task<BlockPlacerNetworkStories.PlacementResult?> item2 = value.Task;
		Stopwatch item3 = value.Age;
		bool item4 = value.Projected;
		bool flag = item3.Elapsed > PendingTimeout;
		if (!item2.IsCompleted && !flag)
		{
			return false;
		}
		_pending = null;
		string text = $"piece {item.Index + 1}/{_total} {item.Piece.Def.Name} rot={item.Piece.Rotation.XTo}/{item.Piece.Rotation.YTo} at {item.Piece.Origin}";
		if (flag && !item2.IsCompleted)
		{
			_failed++;
			Log.Write($"Build: {text} - no answer after {PendingTimeout.TotalSeconds:0}s (story never ran?).");
			return true;
		}
		try
		{
			if (item4)
			{
				_built++;
				Log.Write("Build: " + text + " - requested onto the projection (survival: not verifiable).");
			}
			else if (_grid != null && AnyOccupied(_grid, item.Piece))
			{
				_built++;
				_creative = true;
				Log.Write("Build: " + text + " - placed.");
			}
			else
			{
				_failed++;
				Log.Write("Build: " + text + " - NOT BUILT (no block in its cells; refused by the server or blocked).");
				try
				{
					Diagnose(_grid, item.Piece);
				}
				catch (Exception ex)
				{
					Log.Write("Build: diagnostics for the failed piece threw: " + ex.Message);
				}
			}
		}
		catch (Exception ex2)
		{
			_failed++;
			Log.Write("Build: " + text + " - check threw: " + ex2.Message);
		}
		return true;
	}

	private static bool AnyOccupied(CubeGridComponent grid, PlannedPiece p)
	{
		PieceDef def = p.Def;
		for (int i = def.BoxMin.X; i <= def.BoxMax.X; i++)
		{
			for (int j = def.BoxMin.Y; j <= def.BoxMax.Y; j++)
			{
				for (int k = def.BoxMin.Z; k <= def.BoxMax.Z; k++)
				{
					Int3 @int = p.Rotation.Apply(new Int3(i, j, k)) + p.Origin;
					if (grid.GetBlock(new Vector3I(@int.X, @int.Y, @int.Z)) != null)
					{
						return true;
					}
				}
			}
		}
		return false;
	}

	private static string BlockAt(CubeGridComponent grid, Int3 c)
	{
		Entity block = grid.GetBlock(new Vector3I(c.X, c.Y, c.Z));
		if (block == null)
		{
			return "";
		}
		CubeBlockComponent cubeBlockComponent = block.TryGet<CubeBlockComponent>();
		string obj = cubeBlockComponent?.Definition?.UIData?.Name.ToString() ?? "?";
		string text = ((cubeBlockComponent != null) ? cubeBlockComponent.AABB.Min.ToString() : "?");
		return obj + " (first cell " + text + ")";
	}

	private static void Diagnose(CubeGridComponent grid, PlannedPiece p)
	{
		PieceDef def = p.Def;
		Int3 @int = p.Rotation.Apply(def.BoxMin) + p.Origin;
		Int3 int2 = p.Rotation.Apply(def.BoxMax) + p.Origin;
		Int3 value = new Int3(Math.Min(@int.X, int2.X), Math.Min(@int.Y, int2.Y), Math.Min(@int.Z, int2.Z));
		Int3 value2 = new Int3(Math.Max(@int.X, int2.X), Math.Max(@int.Y, int2.Y), Math.Max(@int.Z, int2.Z));
		Orient.TryGet(p.Rotation, out var o);
		Log.Write($"Build diag: {def.Name} mount={p.Origin} orientation={o} rotated box {value}..{value2}");
		List<string> list = new List<string>();
		int num = 0;
		for (int i = value.X; i <= value2.X; i++)
		{
			for (int j = value.Y; j <= value2.Y; j++)
			{
				for (int k = value.Z; k <= value2.Z; k++)
				{
					string text = BlockAt(grid, new Int3(i, j, k));
					if (text.Length != 0)
					{
						num++;
						if (list.Count < 5)
						{
							list.Add($"({i},{j},{k}) {text}");
						}
					}
				}
			}
		}
		Log.Write((num == 0) ? "Build diag: its box cells are all EMPTY on the client grid (it did not overlap anything)." : ($"Build diag: {num} of its box cells already hold a block (showing {list.Count}): " + string.Join("; ", list)));
		foreach (PiecePort port in def.Ports)
		{
			Vec3 vec = p.Rotation.Apply(port.LocalCentre);
			Int3 int3 = new Int3((int)MathF.Round(vec.X) + p.Origin.X, (int)MathF.Round(vec.Y) + p.Origin.Y, (int)MathF.Round(vec.Z) + p.Origin.Z);
			Int3 int4 = p.Rotation.Apply(port.LocalFacing);
			for (int l = 0; l < 8; l++)
			{
				if (int3.X < value.X)
				{
					break;
				}
				if (int3.X > value2.X)
				{
					break;
				}
				if (int3.Y < value.Y)
				{
					break;
				}
				if (int3.Y > value2.Y)
				{
					break;
				}
				if (int3.Z < value.Z)
				{
					break;
				}
				if (int3.Z > value2.Z)
				{
					break;
				}
				int3 += int4;
			}
			string text2 = BlockAt(grid, int3);
			Log.Write($"Build diag: port facing {int4}: neighbour cell {int3} {((text2.Length == 0) ? "is EMPTY (nothing to mount against)" : ("holds " + text2))}");
		}
	}

	private static bool TryPlace(CubeGridComponent grid, Job job)
	{
		Feature build = Hooks.Build;
		if (build == null || !build.On)
		{
			Log.Write("Build: FAIL - feature off on this game build (" + (Hooks.Build?.OffReason ?? "not checked yet") + ").");
			return false;
		}
		PlannedPiece piece = job.Piece;
		if (!Orient.TryGet(piece.Rotation, out var o))
		{
			Log.Write($"Build: FAIL - Rot3 {piece.Rotation} has no game orientation.");
			return false;
		}
		DefinitionManager instance = Singleton<DefinitionManager>.Instance;
		if (!instance.TryGetDefinition(piece.Def.Composite, out Definition definition) || !(definition is EntityCompositeDefinition composite))
		{
			Log.Write($"Build: FAIL - composite {piece.Def.Composite} is not an EntityCompositeDefinition.");
			return false;
		}
		DefaultPrefabsPostProcessor postProcessor = instance.GetPostProcessor<DefaultPrefabsPostProcessor>();
		if (_placerDef == null)
		{
			_placerDef = instance.GetDefinitionsOfTypeAndDescendants<BlockPlacerEntityComponentDefinition>().FirstOrDefault();
		}
		if (postProcessor == null || _placerDef == null)
		{
			Log.Write("Build: FAIL - no DefaultPrefabsPostProcessor / BlockPlacerEntityComponentDefinition.");
			return false;
		}
		EntityObjectBuilder entityObjectBuilder = _placerDef.DefaultPrefabServerGrid.Get();
		EntityObjectBuilder entityObjectBuilder2 = postProcessor.GetDefaultPrefabFor(composite).Get();
		entityObjectBuilder.OB<HierarchyComponent, HierarchyComponentObjectBuilder>().AddChild(entityObjectBuilder2);
		EntityBundle bundle = new EntityBundle();
		BlockPlacerEntityBundle blockPlacerEntityBundle = new BlockPlacerEntityBundle(bundle, entityObjectBuilder2.Definition<CubeBlockComponent, CubeBlockDefinition>().BoundingBox);
		blockPlacerEntityBundle.Add(entityObjectBuilder, null, isRoot: true);
		blockPlacerEntityBundle.Add(entityObjectBuilder2, null);
		BlockPlacerNetworkStories.VolumePlacementArgs[] volumes = new BlockPlacerNetworkStories.VolumePlacementArgs[1]
		{
			new BlockPlacerNetworkStories.VolumePlacementArgs
			{
				Mountpoint = new Vector3I(piece.Origin.X, piece.Origin.Y, piece.Origin.Z),
				SignedVolume = Vector3I.Zero,
				Rotation = o
			}
		};
		if (job.Index == 0 || _creative)
		{
			_projection = null;
		}
		else if (_projection == null)
		{
			try
			{
				_projection = FindClientProjection();
			}
			catch
			{
				_projection = null;
			}
			if (_projection != null)
			{
				Log.Write("Build: projection found - placing onto the hologram (survival).");
			}
		}
		bool flag = _projection != null;
		Task<BlockPlacerNetworkStories.PlacementResult?> item = (flag ? CallStory(_placeOnProjection, _projection, typeof(ProjectionSourceComponent), bundle, volumes) : CallStory(_placeOnGrid, grid, typeof(CubeGridComponent), bundle, volumes));
		_pending = (job, item, Stopwatch.StartNew(), flag);
		Log.Write($"Build: piece {job.Index + 1}/{_total} {piece.Def.Name} requested: mount={piece.Origin} orientation={o}{(flag ? " (projection)" : "")}");
		return true;
	}

	private static ProjectionSourceComponent? FindClientProjection()
	{
		Session client = Sessions.Client;
		if (client == null)
		{
			return null;
		}
		ProjectionSourceComponent result = null;
		foreach (Entity item in client.GetEntitiesOfType<ProjectionSourceComponent>())
		{
			ProjectionSourceComponent projectionSourceComponent = item.TryGet<ProjectionSourceComponent>();
			if (projectionSourceComponent != null)
			{
				result = projectionSourceComponent;
			}
		}
		return result;
	}
}

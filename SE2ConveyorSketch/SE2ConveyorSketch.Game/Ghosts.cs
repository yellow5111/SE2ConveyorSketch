using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Keen.Game2.Client.GameSystems.BlockPlacement.BlockPlacer;
using Keen.Game2.Client.GameSystems.Render;
using Keen.Game2.Simulation.GameSystems.BlockPlacement.Projections;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Definitions;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Builders;
using Keen.VRage.DCS.Definitions;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Data;
using SE2ConveyorSketch.Sketch;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class Ghosts
{
	private sealed class BuildJob
	{
		public object Token = NoToken;

		public List<PlannedPiece> Pieces = new List<PlannedPiece>();

		public int Index;

		public EntityBundle Bundle = new EntityBundle();

		public EntityObjectBuilder? GridEob;

		public bool Problems;

		public int Skipped;

		public readonly List<int> BlockOf = new List<int>();

		public readonly Stopwatch Elapsed = new Stopwatch();
	}

	private const int RebuildMs = 100;

	private const double BudgetMs = 2.0;

	private const long LogGapMs = 1000L;

	private static readonly object NoToken = new object();

	public static bool Enabled = true;

	private static bool _failed;

	private static PreviewHostComponent? _host;

	private static Session? _hostSession;

	private static IEntitySpawner? _spawner;

	private static WorldTransform _hostWt;

	private static bool _hasHostWt;

	private static object? _shownToken;

	private static BuildJob? _job;

	private static long _nextStart;

	private static BlockPlacerEntityComponentDefinition? _placerDef;

	private static readonly Dictionary<Guid, Func<EntityObjectBuilder>?> Prefabs = new Dictionary<Guid, Func<EntityObjectBuilder>>();

	private static long _logAt;

	private static bool _checkedOrientation;

	private static bool _checkedBounds;

	private static int _boundsFixes;

	private static bool _showing;

	private static List<int> _blockOf = new List<int>();

	private static int _selected = -1;

	private static bool _selectBroken;

	private static long NowMs => Environment.TickCount64;

	public static bool Active
	{
		get
		{
			if (_host == null)
			{
				return _job != null;
			}
			return true;
		}
	}

	public static bool Showing
	{
		get
		{
			if (Enabled && !_failed && _host != null)
			{
				return _showing;
			}
			return false;
		}
	}

	public static void Select(int pieceIndex)
	{
		if (_failed || !Enabled || _selectBroken || _host == null || !_showing)
		{
			return;
		}
		try
		{
			int num = ((pieceIndex >= 0 && pieceIndex < _blockOf.Count) ? (_blockOf[pieceIndex] - 1) : (-1));
			if (num < -1)
			{
				num = -1;
			}
			if (num == _selected)
			{
				return;
			}
			if (num >= 0)
			{
				_host.SetSpecialStateForTarget(new ProjectionSourceComponent.ChildRef(new int[2] { 0, num }), HologramState.ProjectorSelected);
				if (_selected < 0)
				{
					Tool.Once("ghost-select", $"Ghosts: selecting a piece ghost via SetSpecialStateForTarget(HologramState.ProjectorSelected) (opacity {HologramState.ProjectorSelected.GetStateEncodedAsOpacity():0.0} vs Projector {HologramState.Projector.GetStateEncodedAsOpacity():0.0}); the overlay outline is the fallback cue.");
				}
			}
			else
			{
				_host.SetSpecialStateForTarget(new ProjectionSourceComponent.ChildRef(new int[2] { 0, 0 }), HologramState.Projector);
			}
			_selected = num;
		}
		catch (Exception ex)
		{
			_selectBroken = true;
			Log.Write("Ghosts: piece selection via SetSpecialStateForTarget failed (" + ex.Message + "); only the overlay outline marks the hovered piece.");
		}
	}

	public static bool Toggle()
	{
		Enabled = !Enabled;
		Log.Write("Ghost preview toggled " + (Enabled ? "ON" : "OFF") + " (Numpad9).");
		if (!Enabled)
		{
			Clear("toggled off");
		}
		return Enabled;
	}

	public static void Sync(SketchController? ctrl, CubeGridComponent? sketchGrid)
	{
		if (_failed || !Enabled)
		{
			return;
		}
		try
		{
			if (ctrl == null || sketchGrid == null)
			{
				Clear("no sketch");
				return;
			}
			Session client = Sessions.Client;
			if (client == null || (_hostSession != null && client != _hostSession))
			{
				Clear("session changed");
				return;
			}
			object obj = ctrl.PreviewToken ?? NoToken;
			if (obj != ((_job != null) ? _job.Token : (_shownToken ?? NoToken)) && NowMs >= _nextStart)
			{
				_nextStart = NowMs + 100;
				_job = new BuildJob
				{
					Token = obj,
					Pieces = ctrl.PreviewPieces.ToList(),
					Problems = ctrl.PreviewHasProblems
				};
				if (_job.Pieces.Count == 0)
				{
					ApplyEmpty(_job.Token);
					_job = null;
				}
			}
			if (_job != null)
			{
				Advance(client, sketchGrid);
			}
			FollowGrid(sketchGrid);
		}
		catch (Exception ex)
		{
			Fail(ex);
		}
	}

	private static void ApplyEmpty(object token)
	{
		_showing = false;
		if (_host != null)
		{
			_host.Entity.Get<ProjectionSourceComponent>().ProjectionData = null;
			Log.Write("Ghosts: 0 pieces");
		}
		_shownToken = token;
	}

	private static void Advance(Session client, CubeGridComponent grid)
	{
		BuildJob job = _job;
		job.Elapsed.Start();
		long timestamp = Stopwatch.GetTimestamp();
		if (!PrepareDefinitions(job))
		{
			_job = null;
			throw new InvalidOperationException("no BlockPlacerEntityComponentDefinition / DefaultPrefabsPostProcessor");
		}
		while (job.Index < job.Pieces.Count)
		{
			AddPiece(job, job.Pieces[job.Index++]);
			if ((double)(Stopwatch.GetTimestamp() - timestamp) * 1000.0 / (double)Stopwatch.Frequency > 2.0)
			{
				break;
			}
		}
		job.Elapsed.Stop();
		if (job.Index < job.Pieces.Count)
		{
			return;
		}
		_job = null;
		if (job.Bundle.Builders.Count <= 1)
		{
			ApplyEmpty(job.Token);
			return;
		}
		long timestamp2 = Stopwatch.GetTimestamp();
		EnsureHost(client, grid);
		_host.Entity.Get<ProjectionSourceComponent>().ProjectionData = job.Bundle;
		_host.Show();
		_shownToken = job.Token;
		_showing = true;
		_blockOf = job.BlockOf;
		_selected = -1;
		double num = (double)(Stopwatch.GetTimestamp() - timestamp2) * 1000.0 / (double)Stopwatch.Frequency;
		double totalMilliseconds = job.Elapsed.Elapsed.TotalMilliseconds;
		if (totalMilliseconds + num > 4.0 || NowMs >= _logAt)
		{
			_logAt = NowMs + 1000;
			Log.Write($"Ghosts: {job.Bundle.Builders.Count - 1} pieces (built in {totalMilliseconds + num:0.0} ms: {totalMilliseconds:0.0} building over frames, {num:0.0} assigning)" + ((job.Skipped > 0) ? $", {job.Skipped} skipped" : "") + (job.Problems ? ", route has problems" : ""));
		}
	}

	private static bool PrepareDefinitions(BuildJob job)
	{
		DefinitionManager instance = Singleton<DefinitionManager>.Instance;
		if (_placerDef == null)
		{
			_placerDef = instance.GetDefinitionsOfTypeAndDescendants<BlockPlacerEntityComponentDefinition>().FirstOrDefault();
		}
		if (_placerDef == null || instance.GetPostProcessor<DefaultPrefabsPostProcessor>() == null)
		{
			return false;
		}
		if (job.GridEob == null)
		{
			job.GridEob = _placerDef.DefaultPrefabServerGrid.Get();
			job.Bundle.Add(job.GridEob, null, isRoot: true);
		}
		return true;
	}

	private static Func<EntityObjectBuilder>? PrefabFor(Guid composite)
	{
		if (Prefabs.TryGetValue(composite, out Func<EntityObjectBuilder> value))
		{
			return value;
		}
		Func<EntityObjectBuilder> func = null;
		DefinitionManager instance = Singleton<DefinitionManager>.Instance;
		if (instance.TryGetDefinition(composite, out Definition definition) && definition is EntityCompositeDefinition composite2)
		{
			PrefabDefinition prefab = instance.GetPostProcessor<DefaultPrefabsPostProcessor>().GetDefaultPrefabFor(composite2);
			func = () => prefab.Get();
		}
		Prefabs[composite] = func;
		return func;
	}

	private static void AddPiece(BuildJob job, PlannedPiece piece)
	{
		Func<EntityObjectBuilder> func = PrefabFor(piece.Def.Composite);
		if (func == null || !Orient.TryGet(piece.Rotation, out var o))
		{
			job.BlockOf.Add(-1);
			job.Skipped++;
			return;
		}
		EntityObjectBuilder entityObjectBuilder = func();
		Quaternion quaternion = o.GetQuaternion();
		Vector3I position = new Vector3I(piece.Origin.X, piece.Origin.Y, piece.Origin.Z);
		RelativeTransform relativeTransform = CorrectBounds(transform: new RelativeTransform(CubeGridCoords.GridToLocal(position), quaternion), blockEob: entityObjectBuilder, piece: piece, orientation: o);
		entityObjectBuilder.OB<ChildTransformComponent, ChildTransformComponentObjectBuilder>().Transform = relativeTransform;
		if (job.Problems)
		{
			try
			{
				entityObjectBuilder.OB<CubeBlockComponent, CubeBlockObjectBuilder>().Color = new ColorHSV(0f, 0.8f, 0.9f, 1f);
				Tool.Once("ghost-tint", "Ghosts: route has problems - ghost blocks tinted red via CubeBlockObjectBuilder.Color (experiment; may not show).");
			}
			catch (Exception ex)
			{
				Tool.Once("ghost-tint-fail", "Ghosts: tint experiment failed: " + ex.Message);
			}
		}
		job.BlockOf.Add(job.Bundle.Builders.Count);
		job.GridEob.OB<HierarchyComponent, HierarchyComponentObjectBuilder>().AddChild(entityObjectBuilder);
		job.Bundle.Add(entityObjectBuilder);
	}

	private static RelativeTransform CorrectBounds(EntityObjectBuilder blockEob, PlannedPiece piece, IntegerOrientation orientation, RelativeTransform transform)
	{
		try
		{
			var (boundingBoxI, integerOrientation) = blockEob.Definition<CubeBlockComponent, CubeBlockDefinition>().ComputeBlockBoundsAndRotation(transform);
			if (!_checkedOrientation)
			{
				_checkedOrientation = true;
				Log.Write($"Ghosts: orientation check {piece.Def.Name}: asked {orientation}, game bounds say {integerOrientation} {((integerOrientation == orientation) ? "(match)" : "(MISMATCH)")}.");
			}
			Int3 @int = piece.Rotation.Apply(piece.Def.BoxMin) + piece.Origin;
			Int3 int2 = piece.Rotation.Apply(piece.Def.BoxMax) + piece.Origin;
			Vector3I vector3I = new Vector3I(Math.Min(@int.X, int2.X), Math.Min(@int.Y, int2.Y), Math.Min(@int.Z, int2.Z));
			Vector3I vector3I2 = vector3I - boundingBoxI.Min;
			if (!_checkedBounds)
			{
				_checkedBounds = true;
				Log.Write($"Ghosts: bounds check {piece.Def.Name}: expected min {vector3I}, game says {boundingBoxI.Min}..{boundingBoxI.Max} -> {((vector3I2 == Vector3I.Zero) ? "match" : $"shifting by {vector3I2}")}.");
			}
			if (vector3I2 == Vector3I.Zero)
			{
				return transform;
			}
			_boundsFixes++;
			return new RelativeTransform(transform.Position + CubeGridCoords.GridToLocal(vector3I2), transform.Orientation);
		}
		catch (Exception ex)
		{
			Tool.Once("ghost-bounds-fail", "Ghosts: bounds check unavailable (" + ex.Message + "); using the origin cell as is.");
			return transform;
		}
	}

	private static void EnsureHost(Session client, CubeGridComponent grid)
	{
		if (_host == null)
		{
			IEntitySpawner entitySpawner = client.Get<IEntitySpawner>();
			WorldTransform worldTransform = grid.Entity.Data.Get<WorldTransform>();
			EntityObjectBuilder entityObjectBuilder = _placerDef.PreviewerPrefab.Get();
			entityObjectBuilder.OB<WorldTransformComponent, WorldTransformComponentObjectBuilder>().Transform = worldTransform;
#if SE2_40
			_host = entitySpawner.SpawnEntity(entityObjectBuilder, default(DEntityBuilder)).Get<PreviewHostComponent>();
#else
			_host = entitySpawner.SpawnEntity(new Keen.VRage.Core.Game.Systems.GameEntitySerializer.EntityInitArgs { Builder = entityObjectBuilder }).Get<PreviewHostComponent>();
#endif
			_spawner = entitySpawner;
			_hostSession = client;
			_hostWt = worldTransform;
			_hasHostWt = true;
			Log.Write("Ghost host spawned (PreviewHostComponent via IEntitySpawner.SpawnEntity on the client session).");
		}
	}

	private static void FollowGrid(CubeGridComponent grid)
	{
		if (_host != null)
		{
			WorldTransform transform = grid.Entity.Data.Get<WorldTransform>();
			if (!_hasHostWt || !(transform.Position == _hostWt.Position) || !(transform.Orientation == _hostWt.Orientation))
			{
				_host.Data.SetWorldTransform(in transform);
				_hostWt = transform;
				_hasHostWt = true;
			}
		}
	}

	public static void Clear(string why = "")
	{
		_job = null;
		_showing = false;
		_selected = -1;
		_blockOf = new List<int>();
		_shownToken = null;
		_nextStart = 0L;
		PreviewHostComponent host = _host;
		IEntitySpawner spawner = _spawner;
		_host = null;
		_spawner = null;
		_hostSession = null;
		_hasHostWt = false;
		if (host != null)
		{
			try
			{
				spawner?.DeleteEntity(host.Entity);
			}
			catch (Exception ex)
			{
				Log.Write("Ghosts: despawn failed (" + ex.Message + "); the host is dropped anyway (the session it lived in may be gone).");
			}
			Log.Write("Ghosts cleared" + ((why.Length > 0) ? (" (" + why + ")") : "") + ".");
		}
	}

	private static void Fail(Exception ex)
	{
		if (!_failed)
		{
			Log.Write($"Ghost preview: FAILED - ghosts are off for this session, the line overlay is unaffected. {ex}");
		}
		_failed = true;
		Clear("failure");
	}
}

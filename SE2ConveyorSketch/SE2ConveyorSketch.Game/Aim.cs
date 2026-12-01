using System;
using System.Collections.Generic;
using System.Linq;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Model;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Collections.Readers;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using SE2ConveyorSketch.Sketch;

namespace SE2ConveyorSketch.Game;

internal static class Aim
{
	public const float Range = 30f;

	private const float PortPickCells = 6f;

	private static Session? _cameraSession;

	private static Entity? _cameraSystem;

	public static bool TryGetCamera(Session session, out WorldTransform wt)
	{
		wt = default;
		if (session != _cameraSession || _cameraSystem == null)
		{
			_cameraSession = session;
			_cameraSystem = session.GetEntitiesOfType<CameraSystemComponent>().FirstOrDefault();
		}
		Entity entity = _cameraSystem?.TryGet<CameraSystemComponent>()?.RenderCameraEntity;
		if (entity == null)
		{
			return false;
		}
		wt = entity.Data.Get<WorldTransform>();
		return true;
	}

	public static AimResult? Compute(Session client, CubeGridComponent? sketchGrid, CubeGridComponent? lastGrid, double screenW, double screenH, out bool sketchGridGone)
	{
		sketchGridGone = false;
		if (!TryGetCamera(client, out var wt))
		{
			return null;
		}
		Vector3 value = Vector3.Transform(new Vector3(0f, 0f, -1f), wt.Orientation);
		CubeBlockComponent cubeBlockComponent = null;
		CubeGridComponent cubeGridComponent = null;
		WorldTransform worldTransform = default;
		float num = 30f;
		bool flag = false;
		bool flag2 = false;
		WorldTransform worldTransform2 = default;
		WorldTransform worldTransform3 = default;
		foreach (Entity item in client.GetEntitiesOfType<CubeGridComponent>())
		{
			CubeGridComponent cubeGridComponent2 = item.TryGet<CubeGridComponent>();
			if (cubeGridComponent2 == null)
			{
				continue;
			}
			bool flag3 = cubeGridComponent2 == sketchGrid;
			if (sketchGrid != null && !flag3)
			{
				continue;
			}
			WorldTransform worldTransform4 = item.Data.Get<WorldTransform>();
			if (Length(worldTransform4.Position - wt.Position) > 2000f)
			{
				if (flag3)
				{
					flag = true;
					worldTransform2 = worldTransform4;
				}
				continue;
			}
			if (flag3)
			{
				flag = true;
				worldTransform2 = worldTransform4;
			}
			if (cubeGridComponent2 == lastGrid)
			{
				flag2 = true;
				worldTransform3 = worldTransform4;
			}
			Quaternion rotation = Quaternion.Inverse(worldTransform4.Orientation);
			Vector3 vector = Vector3.Transform((Vector3)ILSpyHelper_AsRefReadOnly(wt.Position - worldTransform4.Position), rotation);
			Vector3 localEndPoint = vector + Vector3.Transform(value, rotation) * 30f;
			try
			{
				if (cubeGridComponent2.TryGetClosestIntersectedBlock(vector, localEndPoint, out float intersectionDistanceFraction, out CubeBlockComponent intersectedBlock).HasValue && intersectedBlock != null && intersectionDistanceFraction * 30f < num)
				{
					cubeBlockComponent = intersectedBlock;
					cubeGridComponent = cubeGridComponent2;
					worldTransform = worldTransform4;
					num = intersectionDistanceFraction * 30f;
				}
			}
			catch
			{
			}
		}
		CubeGridComponent cubeGridComponent3;
		WorldTransform grid;
		if (sketchGrid != null)
		{
			if (!flag)
			{
				sketchGridGone = true;
				return null;
			}
			cubeGridComponent3 = sketchGrid;
			grid = worldTransform2;
			if (cubeGridComponent != sketchGrid)
			{
				cubeBlockComponent = null;
			}
		}
		else if (cubeGridComponent != null)
		{
			cubeGridComponent3 = cubeGridComponent;
			grid = worldTransform;
		}
		else
		{
			if (!flag2)
			{
				return null;
			}
			cubeGridComponent3 = lastGrid;
			grid = worldTransform3;
		}
		ViewFrame viewFrame = new ViewFrame(wt, grid, screenW, screenH);
		Quaternion rotation2 = Quaternion.Inverse(grid.Orientation);
		Vector3 vector2 = Vector3.Transform((Vector3)ILSpyHelper_AsRefReadOnly(wt.Position - grid.Position), rotation2);
		Vector3 vector3 = Vector3.Transform(value, rotation2);
		float num2 = MathF.Sqrt(vector3.X * vector3.X + vector3.Y * vector3.Y + vector3.Z * vector3.Z);
		if (num2 > 1E-06f)
		{
			vector3 /= num2;
		}
		AimInput aimInput = new AimInput
		{
			RayOrigin = new Vec3(4f * vector2.X, 4f * vector2.Y, 4f * vector2.Z),
			RayDir = new Vec3(vector3.X, vector3.Y, vector3.Z),
			ToScreen = ((ViewFrame)viewFrame).ToScreen,
			Crosshair = new Vec2((float)(screenW * 0.5), (float)(screenH * 0.5))
		};
		if (cubeBlockComponent != null && cubeGridComponent == cubeGridComponent3)
		{
			Vector3 vector4 = vector2 + vector3 * num;
			aimInput.AimedFreePort = NearestFreePort(cubeGridComponent3, cubeBlockComponent, 4f * vector4);
		}
		return new AimResult
		{
			Grid = cubeGridComponent3,
			View = viewFrame,
			Input = aimInput,
			HitBlock = (cubeBlockComponent != null)
		};
		static ref readonly T ILSpyHelper_AsRefReadOnly<T>(in T temp)
		{
			//ILSpy generated this function to help ensure overload resolution can pick the overload using 'in'
			return ref temp;
		}
	}

	private static PortRef? NearestFreePort(CubeGridComponent grid, CubeBlockComponent block, Vector3 hitCells)
	{
		ConveyorComponent conveyorComponent = block.Entity.TryGet<ConveyorComponent>();
		ConveyorSubgraph conveyorSubgraph = conveyorComponent?.ConveyorSubgraph;
		if (conveyorComponent == null || conveyorSubgraph == null)
		{
			return null;
		}
		HashSetReader<DummyTypeDefinition> pipeableDummies = Singleton<DefinitionManager>.Instance.GetConfiguration<ConveyorSystemConfiguration>().PipeableDummies;
		Vector3I firstOccupiedCell = block.GetFirstOccupiedCell();
		RelativeTransform relativeTransform = conveyorComponent.Data.Get<RelativeTransform>();
		long blockKey = BlockKey(firstOccupiedCell);
		PortRef result = null;
		float num = 6f;
		foreach (ModelDummy dummy in conveyorComponent.Model.Definition.Dummies)
		{
			if (dummy.Type != null && pipeableDummies.Contains(dummy.Type) && !string.IsNullOrEmpty(dummy.Name) && conveyorSubgraph.ExternalEdges.TryGetValue(dummy.Name, out var _))
			{
				RelativeTransform relativeTransform2 = relativeTransform * dummy.Transform.Transform;
				Vector3 vector = 4f * relativeTransform2.Position;
				float num2 = Vector3.Distance(vector, hitCells);
				if (!(num2 > num) && !ConveyorElementTranslator.TraverseFromDummy(block.Entity, firstOccupiedCell, grid, dummy, relativeTransform, conveyorComponent).HasValue)
				{
					num = num2;
					Int3 facing = Catalog.RoundDir(relativeTransform2.Orientation.GetForward());
					result = new PortRef(blockKey, dummy.Name, Catalog.SnapPortCentre(vector, facing), facing, Catalog.SizeOf(dummy.Scale));
				}
			}
		}
		return result;
	}

	internal static void AppendFreePorts(CubeGridComponent grid, ConveyorComponent conveyor, ConveyorSystemConfiguration config, List<PortRef> into)
	{
		ConveyorSubgraph conveyorSubgraph = conveyor.ConveyorSubgraph;
		if (conveyorSubgraph == null)
		{
			return;
		}
		CubeBlockComponent block = conveyor.Block;
		HashSetReader<DummyTypeDefinition> pipeableDummies = config.PipeableDummies;
		Vector3I firstOccupiedCell = block.GetFirstOccupiedCell();
		RelativeTransform relativeTransform = conveyor.Data.Get<RelativeTransform>();
		long blockKey = BlockKey(firstOccupiedCell);
		foreach (ModelDummy dummy in conveyor.Model.Definition.Dummies)
		{
			if (dummy.Type != null && pipeableDummies.Contains(dummy.Type) && !string.IsNullOrEmpty(dummy.Name) && conveyorSubgraph.ExternalEdges.TryGetValue(dummy.Name, out var _) && !ConveyorElementTranslator.TraverseFromDummy(block.Entity, firstOccupiedCell, grid, dummy, relativeTransform, conveyor).HasValue)
			{
				RelativeTransform relativeTransform2 = relativeTransform * dummy.Transform.Transform;
				Vector3 c = 4f * relativeTransform2.Position;
				Int3 facing = Catalog.RoundDir(relativeTransform2.Orientation.GetForward());
				into.Add(new PortRef(blockKey, dummy.Name, Catalog.SnapPortCentre(c, facing), facing, Catalog.SizeOf(dummy.Scale)));
			}
		}
	}

	internal static Vector3I CellOfKey(long key)
	{
		return new Vector3I(Signed(key >> 42), Signed(key >> 21), Signed(key));
		static int Signed(long v)
		{
			return (int)((v & 0x1FFFFF) << 11) >> 11;
		}
	}

	private static long BlockKey(Vector3I c)
	{
		return ((long)(c.X & 0x1FFFFF) << 42) | ((long)(c.Y & 0x1FFFFF) << 21) | (c.Z & 0x1FFFFF);
	}

	private static float Length(Vector3D v)
	{
		return (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
	}
}

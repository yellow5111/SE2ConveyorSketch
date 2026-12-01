using System;
using System.Collections.Generic;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.GameSystems.Queries;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Memory;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Queries;
using SE2ConveyorSketch.Sketch;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class Terrain
{
	private const long CacheMs = 200L;

	private static Session? _physSession;

	private static IPhysics? _physics;

	private static bool _broken;

	private static long _brokenAt;

	private const long RetryAfterMs = 10000L;

	private static readonly Dictionary<(Vec3, Vec3, float), float> Cache = new Dictionary<(Vec3, Vec3, float), float>();

	private static long _cacheUntil;

	private static Vector3D _cacheGridPos;

	private static Quaternion _cacheGridRot;

	public static Func<Vec3, Vec3, float, float>? Make(Session client, in ViewFrame vf)
	{
		if (_broken && client == _physSession)
		{
			if (Environment.TickCount64 - _brokenAt < 10000)
			{
				return null;
			}
			_physSession = null;
		}
		if (client != _physSession)
		{
			_physSession = client;
			_physics = null;
			_broken = false;
			Cache.Clear();
			try
			{
				_physics = client.Get<IPhysics>();
			}
			catch (Exception ex)
			{
				Tool.Once("terrain-none", "Terrain check off: the client session has no IPhysics (" + ex.Message + ").");
			}
			if (_physics == null)
			{
				_broken = true;
				_brokenAt = Environment.TickCount64;
				Tool.Once("terrain-none", "Terrain check off: the client session has no IPhysics.");
				return null;
			}
			Log.Write("Terrain check: using the client session's physics.");
		}
		Vector3D gp = vf.GridPos;
		Quaternion gr = vf.GridRot;
		return (Vec3 start, Vec3 dir, float max) => FreeLength(client, gp, gr, start, dir, max);
	}

	private static float FreeLength(Session client, Vector3D gp, Quaternion gr, Vec3 start, Vec3 dir, float maxCells)
	{
		long tickCount = Environment.TickCount64;
		if (tickCount > _cacheUntil || gp != _cacheGridPos || gr != _cacheGridRot)
		{
			Cache.Clear();
			_cacheUntil = tickCount + 200;
			_cacheGridPos = gp;
			_cacheGridRot = gr;
		}
		(Vec3, Vec3, float) key = (new Vec3(MathF.Round(start.X * 2f) / 2f, MathF.Round(start.Y * 2f) / 2f, MathF.Round(start.Z * 2f) / 2f), dir, maxCells);
		if (Cache.TryGetValue(key, out var value))
		{
			return value;
		}
		float num = maxCells;
		try
		{
			Vector3 value2 = new Vector3(start.X * 0.25f, start.Y * 0.25f, start.Z * 0.25f);
			Vector3D position = gp + (Vector3D)Vector3.Transform(value2, gr);
			Vector3 vector = Vector3.Transform(new Vector3(dir.X, dir.Y, dir.Z), gr);
			float num2 = maxCells * 0.25f;
			Buffer<DEntity> ignoredEntities = default;
			foreach (Entity item in client.GetEntitiesOfType<CubeGridComponent>())
			{
				ignoredEntities.Add(item.DEntity);
			}
			foreach (Entity item2 in client.GetEntitiesOfType<CharacterComponent>())
			{
				ignoredEntities.Add(item2.DEntity);
			}
			using RayCastArgs args = new RayCastArgs
			{
				Position = position,
				Direction = vector * num2,
				IgnoredEntities = ignoredEntities
			};
			using Buffer<SweepQueryHit> buffer = default;
			_physics.CastRay(buffer, in args, CollisionPreset.Closest);
			for (int i = 0; i < buffer.Count; i++)
			{
				if (Entity.TryGetFromDataEntity(new DEntityContext(client.Scene, buffer[i].Body))?.TryGet<CubeGridComponent>() == null)
				{
					num = MathF.Min(num, (float)(buffer[i].Fraction * (double)maxCells));
				}
			}
		}
		catch (Exception ex)
		{
			_broken = true;
			_brokenAt = Environment.TickCount64;
			Tool.Once("terrain-fail", "Terrain check off for 10 s: raycast failed (" + ex.Message + ").");
			return maxCells;
		}
		Cache[key] = num;
		return num;
	}
}

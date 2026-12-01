using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Definitions;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Model;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Definitions;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Game.Components.Models;
using Keen.VRage.Library.Collections.Readers;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using SE2ConveyorSketch.Sketch;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class Catalog
{
	private sealed record PortInfo(string Name, Vector3 LocalPos, Int3 Facing, PipeSize Size);

	private sealed class Info
	{
		public required string Name;

		public required Guid Id;

		public required BoundingBoxI Box;

		public required string UiName;

		public required List<PortInfo> Ports;
	}

	private sealed class Sample
	{
		public required Info Info;

		public required ConveyorComponent Conveyor;

		public required IntegerOrientation Orientation;

		public required Rot3 Rot;

		public required Vector3I M;

		public required Vec3 OLocal;
	}

	private static readonly Guid Straight50 = new Guid("b37eaf8a-c225-48e0-bdc6-5ac959ad179b");

	private static readonly Guid Slice50 = new Guid("b0be132b-783b-4247-ac74-125ecc94c44d");

	private static readonly Guid Curve50 = new Guid("795d9455-901a-4065-a212-f17791b6f3f3");

	private static readonly Guid JunctionT50 = new Guid("e4b36ef3-a3ec-41db-84f4-a1e6da87839f");

	private static readonly Guid JunctionCross50 = new Guid("d832ec44-db37-4084-a49a-95813562d548");

	private static readonly Guid JunctionNode50 = new Guid("580afeb0-9a1d-4a80-b2d0-35daa096d79f");

	private static readonly Guid Straight250 = new Guid("45995656-b1d7-4002-81b1-3259aaafc847");

	private static readonly Guid Short150 = new Guid("848db54b-8b61-4ee3-84e1-dcb7d804bbf5");

	private static readonly Guid Slice150 = new Guid("3b29044c-03fa-45f4-b9b4-af55a155147e");

	private static readonly Guid Curve200 = new Guid("f00ecd1b-2b8c-4dec-aa24-d8ca89964ec7");

	private static readonly Guid JunctionT250 = new Guid("fa572fe6-070b-401d-b6eb-3913b84c4730");

	private static readonly Guid JunctionNode250 = new Guid("cc4a9c59-2f2d-44fe-a607-c20c2645fd7b");

	private static readonly Guid AdaptorEnd150 = new Guid("887012b9-0df5-4932-83e4-fa45cbeb7478");

	private static readonly (string Name, Guid Id)[] Pieces = new (string, Guid)[13]
	{
		("ConveyorStraight50", Straight50),
		("ConveyorSlice50", Slice50),
		("ConveyorCurve50", Curve50),
		("ConveyorTJunction50", JunctionT50),
		("ConveyorCrossJunction50", JunctionCross50),
		("ConveyorNodeJunction50", JunctionNode50),
		("ConveyorStraight250", Straight250),
		("ConveyorShort150", Short150),
		("ConveyorSlice150", Slice150),
		("ConveyorCurve200", Curve200),
		("ConveyorTJunction250", JunctionT250),
		("ConveyorNodeJunction250", JunctionNode250),
		("ConveyorAdaptorEnd150", AdaptorEnd150)
	};

	private static Dictionary<Guid, Info>? _infos;

	private static Session? _cacheSession;

	private static Session? _dumpSession;

	private static PieceCatalog? _cache;

	private static bool _cacheCalibrated;

	public static PieceCatalog? Build(Session client)
	{
		if (client == _cacheSession && _cache != null && _cacheCalibrated)
		{
			return _cache;
		}
		Dictionary<Guid, Info> dictionary = LoadInfos();
		if (dictionary == null || dictionary.Count == 0)
		{
			return null;
		}
		List<Sample> list = CollectSamples(client, dictionary);
		Dictionary<Guid, Vec3> dictionary2 = Calibrate(list, out var fallback);
		Dictionary<Guid, PieceDef> defs = new Dictionary<Guid, PieceDef>();
		foreach (Info value3 in dictionary.Values)
		{
			Vec3 o = (dictionary2.TryGetValue(value3.Id, out var value) ? value : fallback);
			List<PiecePort> ports = value3.Ports.Select((PortInfo p) => new PiecePort(SnapPortCentre(new Vector3(4f * p.LocalPos.X + o.X, 4f * p.LocalPos.Y + o.Y, 4f * p.LocalPos.Z + o.Z), p.Facing), p.Facing, p.Size)).ToList();
			defs[value3.Id] = new PieceDef(value3.Name, value3.Id, new Int3(value3.Box.Min.X, value3.Box.Min.Y, value3.Box.Min.Z), new Int3(value3.Box.Max.X, value3.Box.Max.Y, value3.Box.Max.Z), ports);
		}
		PieceCatalog pieceCatalog = new PieceCatalog
		{
			SmallStraight = D(Straight50),
			SmallSlice = D(Slice50),
			SmallCurve = D(Curve50),
			SmallT = D(JunctionT50),
			SmallCross = D(JunctionCross50),
			SmallNode = D(JunctionNode50),
			LargeStraight = D(Straight250),
			LargeShort = D(Short150),
			LargeSlice = D(Slice150),
			LargeCurve = D(Curve200),
			LargeT = D(JunctionT250),
			LargeNode = D(JunctionNode250),
			AdaptorEnd = D(AdaptorEnd150)
		};
		if (client != _dumpSession)
		{
			_dumpSession = client;
			Dump(defs.Values, dictionary2, fallback);
		}
		SelfCheck(defs, list);
		_cacheSession = client;
		_cache = pieceCatalog;
		_cacheCalibrated = list.Count > 0;
		return pieceCatalog;
		PieceDef? D(Guid g)
		{
			if (!defs.TryGetValue(g, out PieceDef value2))
			{
				return null;
			}
			return value2;
		}
	}

	private static Dictionary<Guid, Info>? LoadInfos()
	{
		if (_infos != null)
		{
			return _infos;
		}
		Dictionary<Guid, Info> dictionary = new Dictionary<Guid, Info>();
		try
		{
			DefinitionManager instance = Singleton<DefinitionManager>.Instance;
			HashSetReader<DummyTypeDefinition> pipeableDummies = instance.GetConfiguration<ConveyorSystemConfiguration>().PipeableDummies;
			DefaultPrefabsPostProcessor postProcessor = instance.GetPostProcessor<DefaultPrefabsPostProcessor>();
			(string, Guid)[] pieces = Pieces;
			for (int i = 0; i < pieces.Length; i++)
			{
				var (text, guid) = pieces[i];
				try
				{
					if (!instance.TryGetDefinition(guid, out Definition definition) || !(definition is EntityCompositeDefinition composite))
					{
						Log.Write($"Catalog: {text} ({guid}) is not a known composite - slot will be empty.");
						continue;
					}
					EntityObjectBuilder prefab = postProcessor.GetDefaultPrefabFor(composite).Get();
					CubeBlockDefinition cubeBlockDefinition = prefab.Definition<CubeBlockComponent, CubeBlockDefinition>();
					ModelComponentDefinition modelComponentDefinition = prefab.Definition<ModelComponent, ModelComponentDefinition>();
					List<PortInfo> list = new List<PortInfo>();
					foreach (ModelDummy dummy in modelComponentDefinition.Dummies)
					{
						if (dummy.Type != null && pipeableDummies.Contains(dummy.Type) && !string.IsNullOrEmpty(dummy.Name))
						{
							Vector3 position = dummy.Transform.Transform.Position;
							Vector3 forward = dummy.Transform.Transform.Orientation.GetForward();
							list.Add(new PortInfo(dummy.Name, position, RoundDir(forward), SizeOf(dummy.Scale)));
						}
					}
					dictionary[guid] = new Info
					{
						Name = text,
						Id = guid,
						Box = cubeBlockDefinition.BoundingBox,
						Ports = list,
						UiName = (cubeBlockDefinition.UIData?.Name.ToString() ?? "")
					};
				}
				catch (Exception ex)
				{
					Log.Write("Catalog: " + text + " failed to load: " + ex.Message);
				}
			}
		}
		catch (Exception value)
		{
			Log.Write($"Catalog: definitions unavailable: {value}");
			return null;
		}
		_infos = dictionary;
		return dictionary;
	}

	private static List<Sample> CollectSamples(Session client, Dictionary<Guid, Info> infos)
	{
		List<Sample> list = new List<Sample>();
		Dictionary<string, Info> dictionary = (from i in infos.Values
			where i.UiName.Length > 0
			group i by i.UiName into g
			where g.Count() == 1
			select g).ToDictionary((IGrouping<string, Info> g) => g.Key, (IGrouping<string, Info> g) => g.First());
		int num = 0;
		int num2 = 0;
		foreach (Entity item in client.GetEntitiesOfType<CubeGridComponent>())
		{
			CubeGridComponent cubeGridComponent = item.TryGet<CubeGridComponent>();
			if (cubeGridComponent == null)
			{
				continue;
			}
			List<ConveyorComponent> conveyors = new List<ConveyorComponent>();
			cubeGridComponent.VisitAllBlocksWithComponent((ConveyorComponent c) =>
			{
				conveyors.Add(c);
			}, includeSubgrids: false);
			if (num >= 3000)
			{
				break;
			}
			foreach (ConveyorComponent item2 in conveyors)
			{
				if (++num > 3000)
				{
					break;
				}
				CubeBlockComponent block = item2.Block;
				Info value = null;
				try
				{
					EntityCompositeDefinition composition = block.Entity.GetComposition();
					if (composition != null && infos.TryGetValue(composition.Guid, out Info value2))
					{
						value = value2;
					}
				}
				catch
				{
				}
				if (value == null)
				{
					string key = block.Definition?.UIData?.Name.ToString() ?? "";
					dictionary.TryGetValue(key, out value);
				}
				if (value == null)
				{
					num2++;
					continue;
				}
				IntegerOrientation blockOrientation = block.BlockOrientation;
				Vector3I m = block.AABB.Min - RotatedBoxMin(value.Box, blockOrientation);
				Rot3 rot = Orient.ToRot3(blockOrientation);
				Vector3 vector = 4f * item2.Data.Get<RelativeTransform>().Position;
				Vec3 v = new Vec3(vector.X - (float)m.X, vector.Y - (float)m.Y, vector.Z - (float)m.Z);
				Vec3 oLocal = new Vec3(Dot(v, rot.XTo), Dot(v, rot.YTo), Dot(v, rot.ZTo));
				list.Add(new Sample
				{
					Info = value,
					Conveyor = item2,
					Orientation = blockOrientation,
					Rot = rot,
					M = m,
					OLocal = oLocal
				});
			}
		}
		Log.Write($"Catalog calibration: {list.Count} conveyor blocks matched a catalog piece ({num2} conveyor-capable blocks did not, {num} scanned).");
		return list;
	}

	private static Dictionary<Guid, Vec3> Calibrate(List<Sample> samples, out Vec3 fallback)
	{
		Dictionary<Guid, Vec3> dictionary = new Dictionary<Guid, Vec3>();
		fallback = new Vec3(0f, 0f, 0f);
		int num = 0;
		foreach (IGrouping<Guid, Sample> item in from s in samples
			group s by s.Info.Id)
		{
			List<IGrouping<(float, float, float), Sample>> list = (from s in item
				group s by (MathF.Round(s.OLocal.X * 100f) / 100f, MathF.Round(s.OLocal.Y * 100f) / 100f, MathF.Round(s.OLocal.Z * 100f) / 100f) into v
				orderby v.Count() descending
				select v).ToList();
			(float, float, float) key = list[0].Key;
			dictionary[item.Key] = new Vec3(key.Item1, key.Item2, key.Item3);
			Log.Write($"Catalog calibration {item.First().Info.Name}: {item.Count()} blocks, {list.Count} distinct o_local, chosen {dictionary[item.Key]}" + ((list.Count > 1) ? ("  <-- INCONSISTENT: " + string.Join(" | ", from v in list.Take(4)
				select $"{v.Key} x{v.Count()}")) : ""));
			foreach (Sample item2 in item)
			{
				if (num++ >= 40)
				{
					break;
				}
				Log.Write($"  calib {item2.Info.Name} orient={item2.Orientation} rot={item2.Rot} mount={item2.M} o_local={item2.OLocal}");
			}
		}
		List<Vec3> list2 = dictionary.Values.Distinct().ToList();
		if (list2.Count == 1)
		{
			fallback = list2[0];
			Log.Write($"Catalog calibration: all calibrated pieces agree on o_local={fallback}; used for pieces with no example block.");
		}
		else if (list2.Count > 1)
		{
			Log.Write("Catalog calibration: pieces DISAGREE on o_local (" + string.Join(", ", list2) + "); pieces without an example use 0 - expect offset ports for them.");
		}
		else
		{
			Log.Write("Catalog calibration: NO conveyor blocks on any client grid to calibrate from; o_local = 0 for every piece (port centres may be off by the model-origin offset).");
		}
		return dictionary;
	}

	private static void SelfCheck(Dictionary<Guid, PieceDef> defs, List<Sample> samples)
	{
		if (samples.Count == 0)
		{
			Log.Write("Catalog self-check: skipped (no existing conveyor blocks).");
			return;
		}
		float num = 0f;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		int num5 = 0;
		int num6 = 0;
		HashSetReader<DummyTypeDefinition> pipeableDummies = Singleton<DefinitionManager>.Instance.GetConfiguration<ConveyorSystemConfiguration>().PipeableDummies;
		foreach (Sample sample in samples)
		{
			if (!defs.TryGetValue(sample.Info.Id, out PieceDef value))
			{
				continue;
			}
			num6++;
			RelativeTransform relativeTransform = sample.Conveyor.Data.Get<RelativeTransform>();
			(Vector3, Int3)[] array = new (Vector3, Int3)[3]
			{
				(Vector3.UnitX, sample.Rot.XTo),
				(Vector3.UnitY, sample.Rot.YTo),
				(Vector3.UnitZ, sample.Rot.ZTo)
			};
			for (int i = 0; i < array.Length; i++)
			{
				var (value2, @int) = array[i];
				if (RoundDir(Vector3.Transform(value2, relativeTransform.Orientation)) != @int)
				{
					num4++;
					break;
				}
			}
			foreach (ModelDummy dummy in sample.Conveyor.Model.Definition.Dummies)
			{
				if (dummy.Type == null || !pipeableDummies.Contains(dummy.Type) || string.IsNullOrEmpty(dummy.Name))
				{
					continue;
				}
				int num7 = sample.Info.Ports.FindIndex((PortInfo p) => p.Name == dummy.Name);
				if (num7 >= 0 && num7 < value.Ports.Count)
				{
					RelativeTransform relativeTransform2 = relativeTransform * dummy.Transform.Transform;
					Int3 int2 = RoundDir(relativeTransform2.Orientation.GetForward());
					Vec3 vec = SnapPortCentre(4f * relativeTransform2.Position, int2);
					Vector3 vector = new Vector3(vec.X, vec.Y, vec.Z);
					PiecePort piecePort = value.Ports[num7];
					Vec3 vec2 = sample.Rot.Apply(piecePort.LocalCentre) + new Vec3(sample.M.X, sample.M.Y, sample.M.Z);
					float num8 = MathF.Max(MathF.Abs(vec2.X - vector.X), MathF.Max(MathF.Abs(vec2.Y - vector.Y), MathF.Abs(vec2.Z - vector.Z)));
					num2++;
					if (num8 > num)
					{
						num = num8;
					}
					if (sample.Rot.Apply(piecePort.LocalFacing) != int2)
					{
						num3++;
					}
					if (SizeOf(dummy.Scale) != piecePort.Size)
					{
						num5++;
					}
				}
			}
		}
		Log.Write($"Catalog self-check: {num6} blocks, {num2} ports: max centre error {num:0.###} cells, {num3} facing mismatches, {num5} size mismatches, {num4} blocks whose model rotation differs from the orientation mapping." + ((num > 0.05f || num3 > 0 || num4 > 0) ? "  <-- PROBLEM: route fitting will be off" : "  (OK)"));
	}

	private static void Dump(IEnumerable<PieceDef> defs, Dictionary<Guid, Vec3> offsets, Vec3 fallback)
	{
		StringBuilder stringBuilder = new StringBuilder("Catalog dump (inclusive box, port centres in the piece frame, cells):");
		foreach (PieceDef def in defs)
		{
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder3 = stringBuilder2;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(23, 5, stringBuilder2);
			handler.AppendLiteral("\n  ");
			handler.AppendFormatted(def.Name);
			handler.AppendLiteral(" [");
			handler.AppendFormatted(def.Composite);
			handler.AppendLiteral("] box ");
			handler.AppendFormatted(def.BoxMin);
			handler.AppendLiteral("..");
			handler.AppendFormatted(def.BoxMax);
			handler.AppendLiteral("  o_local=");
			handler.AppendFormatted(offsets.TryGetValue(def.Composite, out var value) ? value.ToString() : (fallback.ToString() + " (fallback)"));
			stringBuilder3.Append(ref handler);
			foreach (PiecePort port in def.Ports)
			{
				stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder4 = stringBuilder2;
				handler = new StringBuilder.AppendInterpolatedStringHandler(26, 3, stringBuilder2);
				handler.AppendLiteral("\n    port ");
				handler.AppendFormatted(port.Size, -5);
				handler.AppendLiteral(" centre=");
				handler.AppendFormatted(port.LocalCentre);
				handler.AppendLiteral(" facing=");
				handler.AppendFormatted(port.LocalFacing);
				stringBuilder4.Append(ref handler);
			}
		}
		Log.Write(stringBuilder.ToString());
	}

	internal static Vector3I RotatedBoxMin(BoundingBoxI box, IntegerOrientation orientation)
	{
		MatrixI transformation = new MatrixI(orientation);
		Vector3I vector3I = new Vector3I(int.MaxValue, int.MaxValue, int.MaxValue);
		for (int i = 0; i < 8; i++)
		{
			Vector3I value = new Vector3I(((i & 1) == 0) ? box.Min.X : box.Max.X, ((i & 2) == 0) ? box.Min.Y : box.Max.Y, ((i & 4) == 0) ? box.Min.Z : box.Max.Z);
			vector3I = Vector3I.Min(vector3I, Vector3I.Transform(value, in transformation));
		}
		return vector3I;
	}

	internal static Int3 RoundDir(Vector3 v)
	{
		return new Int3((int)MathF.Round(v.X), (int)MathF.Round(v.Y), (int)MathF.Round(v.Z));
	}

	internal static Vec3 SnapPortCentre(Vector3 c, Int3 facing)
	{
		return new Vec3(SnapAxis(c.X, facing.X), SnapAxis(c.Y, facing.Y), SnapAxis(c.Z, facing.Z));
	}

	private static float SnapAxis(float v, int facing)
	{
		if (facing == 0)
		{
			return MathF.Round(v * 2f) / 2f;
		}
		return MathF.Floor(v) + 0.5f;
	}

	internal static PipeSize SizeOf(Vector3 scale)
	{
		if (!(Math.Max(Math.Abs(scale.X), Math.Abs(scale.Y)) > 1f))
		{
			return PipeSize.Small;
		}
		return PipeSize.Large;
	}

	private static float Dot(Vec3 v, Int3 a)
	{
		return v.X * (float)a.X + v.Y * (float)a.Y + v.Z * (float)a.Z;
	}
}

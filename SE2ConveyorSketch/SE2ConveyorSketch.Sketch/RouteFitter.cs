using System;
using System.Collections.Generic;
using System.Linq;

namespace SE2ConveyorSketch.Sketch;

internal static class RouteFitter
{
	private sealed record Owned(PlannedPiece Piece, int[] Legs, HashSet<int> SparePorts)
	{
		public (Int3 Min, Int3 Max) Box { get; } = Geometry.Box(Piece);
	}

	private sealed class NodeFit
	{
		public PipeSize Size;

		public Owned? Piece;

		public readonly Dictionary<Int3, float> Reaches = new Dictionary<Int3, float>();
	}

	private sealed record Tube(PieceDef Def, Rot3 Rotation, PiecePort In, PiecePort Out, float Length);

	public static FitPlan Calculate(RouteState route, PieceCatalog catalog, FitCache cache, RouteState? baseRoute = null, FitPlan? basePlan = null)
	{
		string signature;
		using (Prof.Section("fit.calculate"))
		{
			signature = string.Join(";", route.Nodes.Select((RouteNode n) => $"{n.P.X},{n.P.Y},{n.P.Z},{n.Port?.BlockKey}{n.Port?.PortName}")) + "|" + string.Join(";", route.Legs.Select((RouteLeg l) => $"{l.A}-{l.B}"));
			Forest forest = Forest.Analyze(route);
			PipeSize[] sizes = (from i in Enumerable.Range(0, route.Legs.Count)
				select forest.RootSize(route, i)).ToArray();
			bool[] array = new bool[route.Legs.Count];
			HashSet<int> hashSet = new HashSet<int>();
			if (baseRoute != null && basePlan != null && basePlan.Sizes.Length == baseRoute.Legs.Count && baseRoute.Legs.Count > 0 && route.Nodes.Count >= baseRoute.Nodes.Count && route.Legs.Count > baseRoute.Legs.Count && baseRoute.Nodes.Zip(route.Nodes).All(((RouteNode First, RouteNode Second) t) => t.First == t.Second) && baseRoute.Legs.Zip(route.Legs).All(((RouteLeg First, RouteLeg Second) t) => t.First == t.Second))
			{
				int count = baseRoute.Legs.Count;
				for (int num = 0; num < count; num++)
				{
					sizes[num] = basePlan.Sizes[num];
					array[num] = true;
				}
				int a = route.Legs[count].A;
				List<RouteLeg> legs = route.Legs;
				int b = legs[legs.Count - 1].B;
				for (int num2 = 0; num2 < count; num2++)
				{
					if (route.Legs[num2].A == a || route.Legs[num2].B == a || route.Legs[num2].A == b || route.Legs[num2].B == b)
					{
						hashSet.Add(num2);
					}
				}
			}
			else if (baseRoute != null && basePlan != null && basePlan.Sizes.Length == baseRoute.Legs.Count && baseRoute.Legs.Count > 0)
			{
				Dictionary<(Vec3, Vec3), int> dictionary = new Dictionary<(Vec3, Vec3), int>();
				Dictionary<Vec3, int> dictionary2 = new Dictionary<Vec3, int>();
				Dictionary<Vec3, int> dictionary3 = new Dictionary<Vec3, int>();
				for (int num3 = 0; num3 < baseRoute.Legs.Count; num3++)
				{
					Vec3 p = baseRoute.Nodes[baseRoute.Legs[num3].A].P;
					Vec3 p2 = baseRoute.Nodes[baseRoute.Legs[num3].B].P;
					dictionary[(p, p2)] = num3;
					dictionary[(p2, p)] = num3;
					dictionary3[p] = dictionary3.GetValueOrDefault(p) + 1;
					dictionary3[p2] = dictionary3.GetValueOrDefault(p2) + 1;
				}
				foreach (RouteLeg leg in route.Legs)
				{
					Vec3[] array2 = new Vec3[2]
					{
						route.Nodes[leg.A].P,
						route.Nodes[leg.B].P
					};
					foreach (Vec3 key in array2)
					{
						dictionary2[key] = dictionary2.GetValueOrDefault(key) + 1;
					}
				}
				for (int num5 = 0; num5 < route.Legs.Count; num5++)
				{
					Vec3 a2 = route.Nodes[route.Legs[num5].A].P;
					Vec3 b2 = route.Nodes[route.Legs[num5].B].P;
					if (dictionary.TryGetValue((a2, b2), out var value))
					{
						if (dictionary2[a2] != dictionary3.GetValueOrDefault(a2) || dictionary2[b2] != dictionary3.GetValueOrDefault(b2))
						{
							hashSet.Add(num5);
						}
					}
					else
					{
						value = baseRoute.Legs.FindIndex((RouteLeg l) => Geometry.OnSegment(a2, baseRoute.Nodes[l.A].P, baseRoute.Nodes[l.B].P) && Geometry.OnSegment(b2, baseRoute.Nodes[l.A].P, baseRoute.Nodes[l.B].P));
						if (value < 0)
						{
							continue;
						}
						hashSet.Add(num5);
					}
					if (sizes[num5] == PipeSize.Large && basePlan.Sizes[value] == PipeSize.Small)
					{
						sizes[num5] = PipeSize.Small;
					}
					array[num5] = true;
				}
			}
			FitPlan fitPlan = Fit(sizes);
			while (fitPlan.BadLegs.Any((int i) => sizes[i] == PipeSize.Large))
			{
				int[] array3 = fitPlan.BadLegs.Where((int i) => sizes[i] == PipeSize.Large).ToArray();
				FitPlan fitPlan2 = null;
				int[] array4 = array3;
				foreach (int num6 in array4)
				{
					PipeSize[] array5 = (PipeSize[])sizes.Clone();
					array5[num6] = PipeSize.Small;
					FitPlan fitPlan3 = Fit(array5);
					if (fitPlan2 == null || fitPlan3.Result.Problems.Count < fitPlan2.Result.Problems.Count || (fitPlan3.Result.Problems.Count == fitPlan2.Result.Problems.Count && fitPlan3.BadLegs.Count < fitPlan2.BadLegs.Count))
					{
						fitPlan2 = fitPlan3;
					}
					if (fitPlan3.Result.Ok)
					{
						break;
					}
				}
				fitPlan = fitPlan2;
				sizes = fitPlan.Sizes;
			}
			if (fitPlan.Result.Ok)
			{
				for (int num7 = 0; num7 < sizes.Length; num7++)
				{
					if (sizes[num7] != PipeSize.Large && forest.RootSize(route, num7) == PipeSize.Large && (!array[num7] || hashSet.Contains(num7)))
					{
						PipeSize[] array6 = (PipeSize[])sizes.Clone();
						array6[num7] = PipeSize.Large;
						FitPlan fitPlan4 = Fit(array6);
						if (fitPlan4.Result.Ok)
						{
							fitPlan = fitPlan4;
							sizes = fitPlan4.Sizes;
						}
					}
				}
			}
			return fitPlan;
		}
		FitPlan Fit(PipeSize[] s)
		{
			string key2 = string.Concat(signature, "#", string.Concat(s.Select((PipeSize x) => (x != PipeSize.Large) ? 'S' : 'L')));
			if (cache.TryGetAttempt(key2, out FitPlan plan))
			{
				return plan;
			}
			plan = Attempt(route, catalog, cache, s);
			cache.StoreAttempt(key2, plan);
			return plan;
		}
	}

	public static float MaximumReach(PieceCatalog c)
	{
		float num = 1f;
		PieceDef[] array = new PieceDef[7] { c.SmallCurve, c.SmallT, c.SmallCross, c.SmallNode, c.LargeCurve, c.LargeT, c.LargeNode };
		foreach (PieceDef pieceDef in array)
		{
			if (!(pieceDef != null) || !Junction(pieceDef, out var centre))
			{
				continue;
			}
			foreach (PiecePort port in pieceDef.Ports)
			{
				num = Math.Max(num, (port.LocalCentre - centre).Length);
			}
		}
		foreach (Tube item in Tubes(new PieceDef[1] { c.AdaptorEnd }, PipeSize.Small, PipeSize.Large, new Int3(1, 0, 0)))
		{
			num = Math.Max(num, item.Length);
		}
		return num;
	}

	private static FitPlan Attempt(RouteState r, PieceCatalog c, FitCache cache, PipeSize[] sizes)
	{
		FitPlan plan;
		Forest forest;
		List<Owned> placed;
		using (Prof.Section("fit.attempt"))
		{
			plan = new FitPlan
			{
				Sizes = (PipeSize[])sizes.Clone()
			};
			if (r.Nodes.Count == 0 || r.Legs.Count == 0)
			{
				return plan;
			}
			int[][] array = (from num10 in Enumerable.Range(0, r.Nodes.Count)
				select (from index in Enumerable.Range(0, r.Legs.Count)
					where r.Legs[index].A == num10 || r.Legs[index].B == num10
					select index).ToArray()).ToArray();
			NodeFit[] nodes = new NodeFit[r.Nodes.Count];
			forest = Forest.Analyze(r);
			placed = new List<Owned>();
			List<Owned>[] array2 = (from _ in Enumerable.Range(0, r.Legs.Count)
				select new List<Owned>()).ToArray();
			Prof.Scope scope = Prof.Section("fit.nodes");
			for (int n = 0; n < r.Nodes.Count; n++)
			{
				cache.Checkpoint();
				int[] array3 = array[n];
				RouteNode node = r.Nodes[n];
				PipeSize size = (PipeSize)(((int?)node.Port?.Size) ?? (array3.All((int num10) => sizes[num10] == PipeSize.Large) ? 1 : 0));
				NodeFit nodeFit = (nodes[n] = new NodeFit
				{
					Size = size
				});
				Int3[] dirs = array3.Select((int index) => Geometry.Direction(r.Nodes[Other(r.Legs[index], n)].P - node.P)).ToArray();
				Int3[] array4 = dirs;
				foreach (Int3 key in array4)
				{
					nodeFit.Reaches[key] = 0f;
				}
				if (dirs.Distinct().Count() != dirs.Length)
				{
					Fail(array3, $"Node {n + 1} uses a direction twice");
				}
				else if (node.Port != null)
				{
					if (dirs.Length != 0 && (dirs.Length != 1 || dirs[0] != node.Port.Facing))
					{
						Fail(array3, "Port " + node.Port.PortName + " must be a leaf facing its leg");
					}
				}
				else
				{
					if (dirs.Length <= 1 || (dirs.Length == 2 && dirs[0] == -dirs[1]))
					{
						continue;
					}
					IEnumerable<PieceDef> enumerable = (from pieceDef in NodeDefinitions(c, size, dirs)
						where pieceDef != null
						select pieceDef).Cast<PieceDef>().Distinct();
					Owned chosen = null;
					foreach (PieceDef def in enumerable)
					{
						if (!Junction(def, out var centre))
						{
							continue;
						}
						bool flag = (object)def == c.SmallNode || (object)def == c.LargeNode;
						Rot3[] rotations = Geometry.Rotations;
						for (int num = 0; num < rotations.Length; num++)
						{
							Rot3 rot = rotations[num];
							if (def.Ports.Any((PiecePort piecePort) => piecePort.Size != size))
							{
								continue;
							}
							Int3[] facings = def.Ports.Select((PiecePort piecePort) => rot.Apply(piecePort.LocalFacing)).ToArray();
							if (!dirs.All((Int3 value) => facings.Contains(value)) || (!flag && facings.Length != dirs.Length) || !Geometry.Integer(node.P - rot.Apply(centre), out var i))
							{
								continue;
							}
							PlannedPiece pp = new PlannedPiece(def, rot, i);
							if (!dirs.Any((Int3 @int) =>
							{
								PiecePort port2 = def.Ports.First((PiecePort piecePort) => rot.Apply(piecePort.LocalFacing) == @int);
								Vec3 a = Geometry.Centre(pp, port2) - node.P;
								return a.Dot(@int.ToVec3()) < 0f || !Geometry.Near(a, @int.ToVec3() * a.Dot(@int.ToVec3()));
							}))
							{
								Owned owned = new Owned(pp, array3, (from num10 in Enumerable.Range(0, facings.Length)
									where !dirs.Contains(facings[num10])
									select num10).ToHashSet());
								if ((object)chosen == null)
								{
									chosen = owned;
								}
								if (Clear(pp))
								{
									chosen = owned;
									break;
								}
							}
						}
						if (chosen != null && Clear(chosen.Piece))
						{
							break;
						}
					}
					if (chosen == null)
					{
						Fail(array3, $"Node {n + 1}: missing compatible {size.ToString().ToLowerInvariant()} junction or non-integral origin");
						continue;
					}
					nodeFit.Piece = chosen;
					Add(chosen);
					array4 = dirs;
					for (int num = 0; num < array4.Length; num++)
					{
						Int3 d = array4[num];
						PiecePort port = chosen.Piece.Def.Ports.First((PiecePort piecePort) => chosen.Piece.Rotation.Apply(piecePort.LocalFacing) == d);
						nodeFit.Reaches[d] = (Geometry.Centre(chosen.Piece, port) - node.P).Dot(d.ToVec3());
					}
				}
			}
			scope.Dispose();
			Prof.Scope scope2 = Prof.Section("fit.legs");
			int i2;
			for (i2 = 0; i2 < r.Legs.Count; i2++)
			{
				cache.Checkpoint();
				RouteLeg routeLeg = r.Legs[i2];
				Vec3 p = r.Nodes[routeLeg.A].P;
				Vec3 p2 = r.Nodes[routeLeg.B].P;
				if (!Geometry.AxisAligned(p2 - p))
				{
					Fail(new int[1] { i2 }, L(i2) + " is not axis-aligned");
					continue;
				}
				Int3 d2 = Geometry.Direction(p2 - p);
				float length = (p2 - p).Length;
				NodeFit nodeFit2 = nodes[routeLeg.A];
				NodeFit nodeFit3 = nodes[routeLeg.B];
				float num2 = nodeFit2.Reaches[d2];
				float num3 = nodeFit3.Reaches[-d2];
				Vec3 start = p + d2.ToVec3() * num2;
				Vec3 vec = p2 - d2.ToVec3() * num3;
				Tube[] array5 = ((nodeFit2.Size == sizes[i2]) ? null : Tubes(new PieceDef[1] { c.AdaptorEnd }, nodeFit2.Size, sizes[i2], d2).ToArray());
				Tube[] array6 = ((nodeFit3.Size == sizes[i2]) ? null : Tubes(new PieceDef[1] { c.AdaptorEnd }, sizes[i2], nodeFit3.Size, d2).ToArray());
				float num4 = ((array5 == null) ? 0f : (array5.FirstOrDefault()?.Length ?? 0f));
				float num5 = ((array6 == null) ? 0f : (array6.FirstOrDefault()?.Length ?? 0f));
				if ((array5 != null && array5.Length == 0) || (array6 != null && array6.Length == 0))
				{
					Fail(new int[1] { i2 }, L(i2) + ": missing compatible adaptor");
					continue;
				}
				float remaining = length - num2 - num3 - num4 - num5;
				if (remaining < -0.01f)
				{
					Fail(new int[1] { i2 }, $"{L(i2)} too short for a {sizes[i2].ToString().ToLowerInvariant()} corner, needs {(num2 + num3 + num4 + num5) / 4f:0.##} m (has {length / 4f:0.##} m)");
					continue;
				}
				LegKey legKey = new LegKey(p, p2, sizes[i2], num2, num3, nodeFit2.Size, nodeFit3.Size);
				List<Owned> local;
				List<(Int3 Min, Int3 Max)> reserved;
				HashSet<int> blockedBy;
				bool overlappedPlanned;
				Tube[] tubes;
				HashSet<int> impossible;
				using (Prof.Section("fit.leg"))
				{
					if (cache.TryGetLegFailure(legKey, out string message))
					{
						Fail(new int[1] { i2 }, message.Replace("{LEG}", L(i2)));
						continue;
					}
					if (cache.TryGetLeg(legKey, out PlannedPiece[] pieces))
					{
						using (Prof.Section("fit.legReuse"))
						{
							List<Owned> list = pieces.Select((PlannedPiece piece2) => new Owned(piece2, new int[1] { i2 }, new HashSet<int>())).ToList();
							if (!list.Any((Owned o) => placed.Any((Owned x) => Geometry.Overlap(x.Box, o.Box))))
							{
								foreach (Owned item3 in list)
								{
									Add(item3);
									array2[i2].Add(item3);
								}
								continue;
							}
						}
					}
					local = new List<Owned>();
					reserved = new List<(Int3, Int3)>();
					blockedBy = new HashSet<int> { i2 };
					overlappedPlanned = false;
					Owned owned2 = null;
					if (array6 == null)
					{
						goto IL_0f50;
					}
					owned2 = PlaceTube(array6, vec - d2.ToVec3() * num5);
					if (owned2 == null)
					{
						LegFail("{LEG}: adaptor at end is blocked or off lattice");
						continue;
					}
					local.Remove(owned2);
					goto IL_0f50;
					IL_0fa7:
					PieceDef[] defs = ((sizes[i2] != PipeSize.Large) ? new PieceDef[2] { c.SmallStraight, c.SmallSlice } : new PieceDef[3] { c.LargeStraight, c.LargeShort, c.LargeSlice });
					Prof.Scope scope3 = Prof.Section("fit.tubes");
					tubes = (from t in Tubes(defs, sizes[i2], sizes[i2], d2)
						orderby t.Length descending
						select t).ToArray();
					impossible = new HashSet<int>();
					scope3.Dispose();
					using (Prof.Section("fit.tile"))
					{
						if (!Tile(0f))
						{
							LegFail($"{{LEG}}: cannot tile {Math.Max(0f, remaining) / 4f:0.##} m of {sizes[i2].ToString().ToLowerInvariant()} pipe (blocked cells, missing straight, or off lattice)");
							continue;
						}
						if (owned2 != null)
						{
							local.Add(owned2);
						}
						if (!overlappedPlanned)
						{
							cache.StoreLeg(legKey, local.Select((Owned o) => o.Piece).ToArray());
						}
						foreach (Owned item4 in local)
						{
							Add(item4);
							array2[i2].Add(item4);
						}
					}
					goto end_IL_0d80;
					IL_0f50:
					if (array5 == null)
					{
						goto IL_0fa7;
					}
					if (PlaceTube(array5, start) == null)
					{
						LegFail("{LEG}: adaptor at start is blocked or off lattice");
						continue;
					}
					start += d2.ToVec3() * num4;
					goto IL_0fa7;
					end_IL_0d80:;
				}
				void LegFail(string text)
				{
					if (!overlappedPlanned)
					{
						cache.StoreLegFailure(legKey, text);
					}
					Fail(blockedBy, text.Replace("{LEG}", L(i2)));
				}
				bool LocalClear(PlannedPiece p3)
				{
					(Int3 Min, Int3 Max) box = Geometry.Box(p3);
					foreach (Owned item5 in placed)
					{
						if (Geometry.Overlap(item5.Box, box))
						{
							overlappedPlanned = true;
							return false;
						}
					}
					if (reserved.Any(((Int3 Min, Int3 Max) b) => Geometry.Overlap(b, box)))
					{
						return false;
					}
					return !cache.FirstBlocked(p3).HasValue;
				}
				Owned? PlaceTube(IEnumerable<Tube> options, Vec3 at)
				{
					foreach (Tube option in options)
					{
						if (Geometry.Integer(at - option.Rotation.Apply(option.In.LocalCentre), out var i3))
						{
							PlannedPiece plannedPiece = new PlannedPiece(option.Def, option.Rotation, i3);
							if (LocalClear(plannedPiece))
							{
								Owned owned3 = new Owned(plannedPiece, new int[1] { i2 }, new HashSet<int>());
								local.Add(owned3);
								reserved.Add(owned3.Box);
								return owned3;
							}
							(Int3, Int3) b = Geometry.Box(plannedPiece);
							foreach (Owned item6 in placed)
							{
								if (Geometry.Overlap(item6.Box, b))
								{
									blockedBy.UnionWith(item6.Legs);
								}
							}
						}
					}
					return null;
				}
				bool Tile(float offset)
				{
					cache.Checkpoint();
					float num10 = remaining - offset;
					if (MathF.Abs(num10) < 0.01f)
					{
						return true;
					}
					int item2 = (int)MathF.Round(offset * 100f);
					if (!impossible.Add(item2))
					{
						return false;
					}
					Tube[] array8 = tubes;
					foreach (Tube tube in array8)
					{
						if (!(tube.Length > num10 + 0.01f))
						{
							int count = local.Count;
							Owned owned3 = PlaceTube(new Tube[1] { tube }, start + d2.ToVec3() * offset);
							if (!(owned3 == null))
							{
								if (Tile(offset + tube.Length))
								{
									return true;
								}
								local.RemoveAt(count);
								reserved.RemoveAt(reserved.LastIndexOf(owned3.Box));
							}
						}
					}
					return false;
				}
			}
			scope2.Dispose();
			Queue<int> queue = new Queue<int>();
			HashSet<int> hashSet = new HashSet<int>();
			HashSet<int> hashSet2 = new HashSet<int>();
			List<Owned> list2 = new List<Owned>();
			int[] rootNode = forest.RootNode;
			foreach (int item in rootNode)
			{
				if (!hashSet.Add(item))
				{
					continue;
				}
				queue.Enqueue(item);
				while (queue.Count > 0)
				{
					int num6 = queue.Dequeue();
					int[] array7 = array[num6];
					foreach (int num8 in array7)
					{
						if (!hashSet2.Add(num8))
						{
							continue;
						}
						int num9 = Other(r.Legs[num8], num6);
						if (r.Legs[num8].A == num6)
						{
							list2.AddRange(array2[num8]);
						}
						else
						{
							list2.AddRange(array2[num8].AsEnumerable().Reverse());
						}
						if (hashSet.Add(num9))
						{
							Owned piece = nodes[num9].Piece;
							if ((object)piece != null)
							{
								list2.Add(piece);
							}
							queue.Enqueue(num9);
						}
					}
				}
			}
			if (hashSet.Count != r.Nodes.Count)
			{
				Fail(Enumerable.Range(0, r.Legs.Count), "Route contains disconnected nodes");
			}
			if (plan.Result.Problems.Count == 0)
			{
				using (Prof.Section("fit.validate"))
				{
					Validate(r, array, list2, Fail, L);
				}
			}
			plan.Result.Pieces.AddRange(list2.Select((Owned owned3) => owned3.Piece));
			plan.PieceLegs = list2.Select((Owned owned3) => owned3.Legs).ToArray();
			plan.PieceNodes = list2.Select((Owned owned3) => Array.FindIndex(nodes, (NodeFit nf) => nf != null && (object)nf.Piece == owned3)).ToArray();
			return plan;
		}
		void Add(Owned owned3)
		{
			if (cache.FirstBlocked(owned3.Piece).HasValue)
			{
				foreach (Int3 item7 in Geometry.Cells(owned3.Piece))
				{
					if (cache.Occupied(item7))
					{
						Fail(owned3.Legs, $"{L(owned3.Legs[0])} blocked at {item7} ({(float)item7.X / 4f:0.##}, {(float)item7.Y / 4f:0.##}, {(float)item7.Z / 4f:0.##} m)");
					}
				}
			}
			foreach (Owned item8 in placed)
			{
				if (Geometry.Overlap(item8.Box, owned3.Box))
				{
					int[] array8 = owned3.Legs.Intersect(item8.Legs).ToArray();
					IEnumerable<int> legs;
					if (array8.Length == 0)
					{
						legs = owned3.Legs.Concat(item8.Legs);
					}
					else
					{
						IEnumerable<int> enumerable2 = array8;
						legs = enumerable2;
					}
					Fail(legs, L((array8.Length != 0) ? array8[0] : owned3.Legs[0]) + " overlaps another planned piece");
				}
			}
			placed.Add(owned3);
		}
		bool Clear(PlannedPiece p3)
		{
			(Int3, Int3) b = Geometry.Box(p3);
			foreach (Owned item9 in placed)
			{
				if (Geometry.Overlap(item9.Box, b))
				{
					return false;
				}
			}
			return !cache.FirstBlocked(p3).HasValue;
		}
		void Fail(IEnumerable<int> legs, string item2)
		{
			foreach (int leg in legs)
			{
				plan.BadLegs.Add(leg);
			}
			if (!plan.Result.Problems.Contains(item2))
			{
				plan.Result.Problems.Add(item2);
			}
		}
		string L(int leg)
		{
			if (forest.Components > 1 && forest.LegTree[leg] >= 0)
			{
				return $"Route {forest.LegTree[leg] + 1}, leg {forest.LegNo[leg]}";
			}
			return $"Leg {leg + 1}";
		}
	}

	private static int Other(RouteLeg l, int n)
	{
		if (l.A != n)
		{
			return l.A;
		}
		return l.B;
	}

	private static IEnumerable<PieceDef?> NodeDefinitions(PieceCatalog c, PipeSize s, Int3[] dirs)
	{
		bool small = s == PipeSize.Small;
		bool flag = dirs.Any((Int3 d) => dirs.Contains(-d));
		bool flag2 = dirs.Length == 4 && dirs.All((Int3 d) => dirs.Contains(-d));
		yield return (dirs.Length != 2) ? ((!((dirs.Length == 3) & flag)) ? ((flag2 & small) ? c.SmallCross : (small ? c.SmallNode : c.LargeNode)) : (small ? c.SmallT : c.LargeT)) : (small ? c.SmallCurve : c.LargeCurve);
		yield return small ? c.SmallNode : c.LargeNode;
	}

	private static bool Junction(PieceDef def, out Vec3 centre)
	{
		float[] array = new float[3];
		int axis;
		for (axis = 0; axis < 3; axis++)
		{
			float[] fixedValues = (from p in def.Ports
				where Geometry.Component(p.LocalFacing.ToVec3(), axis) == 0f
				select Geometry.Component(p.LocalCentre, axis)).ToArray();
			if (fixedValues.Length == 0 || fixedValues.Any((float v) => MathF.Abs(v - fixedValues[0]) > 0.01f))
			{
				centre = default;
				return false;
			}
			array[axis] = fixedValues[0];
		}
		centre = new Vec3(array[0], array[1], array[2]);
		return true;
	}

	private static IEnumerable<Tube> Tubes(IEnumerable<PieceDef?> defs, PipeSize input, PipeSize output, Int3 direction)
	{
		foreach (PieceDef def in defs.Where((PieceDef d) => d != null).Cast<PieceDef>())
		{
			if (def.Ports.Count != 2)
			{
				continue;
			}
			Rot3[] rotations = Geometry.Rotations;
			for (int num = 0; num < rotations.Length; num++)
			{
				Rot3 rot = rotations[num];
				foreach (PiecePort port in def.Ports)
				{
					PiecePort piecePort = ((def.Ports[0] == port) ? def.Ports[1] : def.Ports[0]);
					if (port.Size == input && piecePort.Size == output && !(rot.Apply(port.LocalFacing) != -direction) && !(rot.Apply(piecePort.LocalFacing) != direction))
					{
						Vec3 a = rot.Apply(piecePort.LocalCentre - port.LocalCentre);
						float num2 = a.Dot(direction.ToVec3());
						if (num2 > 0.01f && Geometry.Near(a, direction.ToVec3() * num2))
						{
							yield return new Tube(def, rot, port, piecePort, num2);
						}
					}
				}
			}
		}
	}

	private static void Validate(RouteState r, int[][] incident, List<Owned> pieces, Action<IEnumerable<int>, string> fail, Func<int, string> L)
	{
		RouteNode[] roots = (from n in Forest.Analyze(r).RootNode
			where incident[n].Length != 0
			select r.Nodes[n]).ToArray();
		(Owned Owner, int Index, int Port, Vec3 P, Int3 D, PipeSize Size)[] ports = pieces.SelectMany((Owned owned, int item) => owned.Piece.Def.Ports.Select((PiecePort port, int pi) => (Owner: owned, Index: item, Port: pi, P: Geometry.Centre(owned.Piece, port), D: owned.Piece.Rotation.Apply(port.LocalFacing), Size: port.Size))).ToArray();
		Dictionary<Int3, List<int>> at = new Dictionary<Int3, List<int>>();
		for (int num = 0; num < ports.Length; num++)
		{
			Int3 key = Key(ports[num].P);
			if (!at.TryGetValue(key, out List<int> value))
			{
				value = (at[key] = new List<int>());
			}
			value.Add(num);
		}
		RouteNode[] array = r.Nodes.Where((RouteNode n, int i) => n.Port != null && incident[i].Length != 0).ToArray();
		(Vec3, Int3)[] source = (from t in r.Nodes.Select((RouteNode n, int i) => (n: n, i: i))
			where t.n.Port == null && incident[t.i].Length == 1
			select (P: t.n.P, D: Geometry.Direction(t.n.P - r.Nodes[Other(r.Legs[incident[t.i][0]], t.i)].P))).ToArray();
		(Owned, int, int, Vec3, Int3, PipeSize)[] array2 = ports;
		for (int num2 = 0; num2 < array2.Length; num2++)
		{
			(Owned Owner, int Index, int Port, Vec3 P, Int3 D, PipeSize Size) p = array2[num2];
			int num3 = Near(p.P).Count((int k) => ports[k].Index != p.Index && ports[k].D == -p.D && ports[k].Size == p.Size);
			int num4 = array.Count((RouteNode n) => Geometry.Near(n.P, p.P) && n.Port.Facing == -p.D && n.Port.Size == p.Size);
			bool flag = source.Any(((Vec3 P, Int3 D) t) => Geometry.Near(t.P, p.P) && p.D == t.D);
			if (num3 + num4 > 1 || (num3 + num4 == 0 && !flag && !p.Owner.SparePorts.Contains(p.Port)))
			{
				fail(p.Owner.Legs, $"{L(p.Owner.Legs[0])}: unmatched or ambiguous port at ({p.P.X / 4f:0.##}, {p.P.Y / 4f:0.##}, {p.P.Z / 4f:0.##} m)");
			}
		}
		int index;
		for (index = 0; index < pieces.Count; index++)
		{
			if (!ports.Where(((Owned Owner, int Index, int Port, Vec3 P, Int3 D, PipeSize Size) tuple) => tuple.Index == index).Any(((Owned Owner, int Index, int Port, Vec3 P, Int3 D, PipeSize Size) tuple) => Near(tuple.P).Any((int k) => ports[k].Index < index && ports[k].D == -tuple.D && ports[k].Size == tuple.Size) || roots.Any((RouteNode n) => Geometry.Near(tuple.P, n.P) && tuple.D == -n.Port.Facing && tuple.Size == n.Port.Size)))
			{
				fail(pieces[index].Legs, L(pieces[index].Legs[0]) + ": piece cannot attach in build order");
			}
		}
		RouteNode[] array3 = array;
		foreach (RouteNode node in array3)
		{
			if (!Near(node.P).Any((int k) => ports[k].D == -node.Port.Facing && ports[k].Size == node.Port.Size))
			{
				fail(Enumerable.Range(0, r.Legs.Count), "Port " + node.Port.PortName + " is not connected");
			}
		}
		static Int3 Key(Vec3 vec)
		{
			return new Int3((int)MathF.Round(vec.X * 8f), (int)MathF.Round(vec.Y * 8f), (int)MathF.Round(vec.Z * 8f));
		}
		IEnumerable<int> Near(Vec3 vec)
		{
			if (!at.TryGetValue(Key(vec), out List<int> value2))
			{
				return Enumerable.Empty<int>();
			}
			return value2.Where((int k) => Geometry.Near(ports[k].P, vec));
		}
	}
}

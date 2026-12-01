using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace SE2ConveyorSketch.Sketch;

public sealed class SketchController
{
	private sealed class JoinWork
	{
		public JoinKey Key;

		public List<(RouteState Trial, int First)> Ranked = new List<(RouteState, int)>();

		public int Next;

		public string Reason = "";

		public string? Refusal;
	}

	private readonly record struct JoinKey(int Version, int Tip, long Block, string Port, Vec3 Target, bool Route);

	private readonly PieceCatalog catalog;

	private readonly SketchSettings settings;

	private readonly FitCache cache;

	private readonly Stack<RouteState> undo = new Stack<RouteState>();

	private RouteState state = new RouteState();

	private AimInput? aim;

	private FitPlan? cached;

	private RouteState? shownState;

	private FitPlan? shown;

	private List<PortRef>? alignPorts;

	private IReadOnlyList<PlannedPiece> previewPieces = Array.Empty<PlannedPiece>();

	private object? previewToken;

	private bool previewProblems;

	private bool previewTentative;

	private FitPlan? tentativePlan;

	private (int, int, Vec3)? tentativeKey;

	private int epoch;

	private FitPlan? joinPlan;

	private FitPlan? joinPlanCache;

	private bool joinPending;

	private (int, int)? lockTip;

	private Int3? lockAxis;

	private float lockSnapped;

	private string levelHint = "";

	private Vec3? rubber;

	private Vec3? hover;

	private RouteState? join;

	private string rejection = "";

	private string axisHint = "";

	private string stopReason = "";

	private int version;

	private JoinKey? joinKey;

	private RouteState? joinCache;

	private int joinFirst;

	private int joinFirstCache;

	private string joinRejection = "";

	private readonly SketchView view = new SketchView();

	private const long TtlMs = 10000L;

	private long checkedAt = Stopwatch.GetTimestamp();

	private static readonly FitPlan Empty = new FitPlan();

	private const float AxisSwitchRatio = 0.6f;

	private const float LengthHold = 0.6f;

	private readonly Dictionary<(Vec3, long, string), bool> alignClear = new Dictionary<(Vec3, long, string), bool>();

	private int alignClearVersion = -1;

	private int alignClearEpoch = -1;

	private FitPlan? publishedPlan;

	private FitPlan? publishedBase;

	private int hoverPiece = -1;

	private string hoverName = "";

	private const int MaxJoinFits = 4;

	private JoinWork? joinWork;

	private const int MaxRouteJoinFits = 8;

	private const string Hints = "LMB place - click route to connect (Shift: branch) - RMB build - Backspace undo - Esc cancel";

	public bool HasStarted => state.Nodes.Count != 0;

	public SketchView View => view;

	private FitPlan Plan
	{
		get
		{
			if (cached == null)
			{
				try
				{
					using (Prof.Section("ctl.plan"))
					{
						cached = (shown = RouteFitter.Calculate(state, catalog, cache, shownState, shown));
					}
					shownState = state.Copy();
				}
				catch (OutOfBudget)
				{
				}
			}
			return cached ?? shown ?? Empty;
		}
	}

	private bool Pending => cached == null;

	public IReadOnlyList<PlannedPiece> PreviewPieces => previewPieces;

	public object? PreviewToken => previewToken;

	public bool PreviewHasProblems => previewProblems;

	public bool PreviewIsTentative => previewTentative;

	private int Snap => Math.Max(1, settings.SnapCells);

	private List<PortRef> AlignmentPorts => alignPorts ?? (alignPorts = aim.GridFreePorts.Where((PortRef p) => !state.Nodes.Any((RouteNode n) => n.Port != null && SamePort(n.Port, p))).DistinctBy((PortRef p) => (BlockKey: p.BlockKey, PortName: p.PortName)).ToList());

	private bool Targeting
	{
		get
		{
			if (state.Tip.HasValue)
			{
				PortRef portRef = aim?.AimedFreePort;
				if ((object)portRef != null && !UsedPort(portRef))
				{
					return !aim.NewRouteModifier;
				}
			}
			return false;
		}
	}

	private bool StartsRoute
	{
		get
		{
			PortRef portRef = aim?.AimedFreePort;
			if ((object)portRef != null && !UsedPort(portRef))
			{
				if (state.Tip.HasValue)
				{
					return aim.NewRouteModifier;
				}
				return true;
			}
			return false;
		}
	}

	public SketchController(PieceCatalog catalog, SketchSettings settings, Func<Int3, bool> isOccupied)
	{
		this.catalog = catalog ?? throw new ArgumentNullException("catalog");
		this.settings = settings ?? throw new ArgumentNullException("settings");
		cache = new FitCache(isOccupied ?? throw new ArgumentNullException("isOccupied"));
	}

	public FitResult Fit()
	{
		cache.Limit(null);
		if (cached == null)
		{
			cached = (shown = RouteFitter.Calculate(state, catalog, cache, shownState, shown));
			shownState = state.Copy();
		}
		FitResult fitResult = new FitResult();
		fitResult.Pieces.AddRange(cached.Result.Pieces);
		fitResult.Problems.AddRange(cached.Result.Problems);
		return fitResult;
	}

	public void InvalidateWorld()
	{
		checkedAt = Stopwatch.GetTimestamp();
		cache.Expire();
		cached = null;
		joinKey = null;
		joinWork = null;
		epoch++;
	}

	public void UpdateAim(AimInput aim)
	{
		this.aim = aim ?? throw new ArgumentNullException("aim");
		cache.Limit(settings.CallBudgetMs);
		Refresh();
	}

	private void Refresh()
	{
		AimInput aimInput = aim;
		alignPorts = null;
		if (Stopwatch.GetTimestamp() - checkedAt > 10000 * Stopwatch.Frequency / 1000)
		{
			InvalidateWorld();
		}
		rubber = (hover = null);
		join = null;
		joinPlan = null;
		joinPending = false;
		rejection = (axisHint = (stopReason = (levelHint = "")));
		int valueOrDefault2;
		bool flag;
		JoinKey? joinKey;
		if (HasStarted)
		{
			hoverPiece = -1;
			hoverName = "";
			int? tip = state.Tip;
			if (tip.HasValue)
			{
				int valueOrDefault = tip.GetValueOrDefault();
				try
				{
					using (Prof.Section("ctl.axisPoint"))
					{
						rubber = AxisPoint(aimInput, valueOrDefault);
					}
				}
				catch (OutOfBudget)
				{
					stopReason = " (checking...)";
				}
			}
			using (Prof.Section("ctl.hover"))
			{
				FitPlan plan = Plan;
				if (cached != null && settings.PieceHover)
				{
					FindPieceHover(aimInput, plan);
				}
				if (!hover.HasValue)
				{
					FindHover(aimInput);
				}
			}
			tip = state.Tip;
			if (tip.HasValue)
			{
				valueOrDefault2 = tip.GetValueOrDefault();
				PortRef aimedFreePort = aimInput.AimedFreePort;
				flag = (object)aimedFreePort != null && !UsedPort(aimedFreePort) && !aimInput.NewRouteModifier;
				if (!flag)
				{
					Vec3? vec = hover;
					if (vec.HasValue)
					{
						Vec3 valueOrDefault3 = vec.GetValueOrDefault();
						if (!aimInput.NewRouteModifier)
						{
							joinKey = new JoinKey(version, valueOrDefault2, 0L, "", valueOrDefault3, Route: true);
							goto IL_021b;
						}
					}
					joinKey = null;
				}
				else
				{
					joinKey = new JoinKey(version, valueOrDefault2, aimInput.AimedFreePort.BlockKey, aimInput.AimedFreePort.PortName, default, Route: false);
				}
				goto IL_021b;
			}
		}
		goto IL_0429;
		IL_021b:
		JoinKey? joinKey2 = joinKey;
		if (joinKey2.HasValue)
		{
			JoinKey valueOrDefault4 = joinKey2.GetValueOrDefault();
			if (this.joinKey != valueOrDefault4)
			{
				try
				{
					using (Prof.Section("ctl.findJoin"))
					{
						if (flag)
						{
							FindJoin(aimInput.AimedFreePort, valueOrDefault2, valueOrDefault4);
						}
						else
						{
							FindRouteJoin(valueOrDefault4.Target, valueOrDefault2, valueOrDefault4);
						}
					}
					this.joinKey = valueOrDefault4;
					joinCache = join;
					joinPlanCache = joinPlan;
					joinRejection = rejection;
					joinFirstCache = joinFirst;
				}
				catch (OutOfBudget)
				{
					join = null;
					joinPlan = null;
					joinPending = true;
					rejection = (flag ? "Checking auto-join..." : "Checking connection...");
				}
			}
			else
			{
				join = joinCache;
				joinPlan = joinPlanCache;
				rejection = joinRejection;
				joinFirst = joinFirstCache;
			}
			if (join != null && aimInput.TerrainFreeLength != null)
			{
				foreach (RouteLeg item in join.Legs.Skip(joinFirst))
				{
					Vec3 p = join.Nodes[item.A].P;
					Vec3 v = join.Nodes[item.B].P - p;
					if (TerrainLength(aimInput, p, Geometry.Direction(v).ToVec3(), v.Length) < v.Length)
					{
						join = null;
						joinPlan = null;
						rejection = (flag ? "Cannot join: stopped at terrain" : "Cannot connect: stopped at terrain");
						break;
					}
				}
			}
		}
		goto IL_0429;
		IL_0429:
		using (Prof.Section("ctl.draw"))
		{
			Draw();
		}
		using (Prof.Section("ctl.preview"))
		{
			UpdatePreview();
		}
		view.HoverPieceIndex = -1;
		if (hoverPiece < 0 || cached == null)
		{
			return;
		}
		if (previewPieces == cached.Result.Pieces)
		{
			view.HoverPieceIndex = hoverPiece;
			return;
		}
		PlannedPiece plannedPiece = cached.Result.Pieces[hoverPiece];
		for (int i = 0; i < previewPieces.Count; i++)
		{
			if (previewPieces[i] == plannedPiece)
			{
				view.HoverPieceIndex = i;
				break;
			}
		}
		if (view.HoverPieceIndex >= 0)
		{
			return;
		}
		(Int3, Int3) a = Geometry.Box(plannedPiece);
		for (int j = 0; j < previewPieces.Count; j++)
		{
			if (Geometry.Overlap(a, Geometry.Box(previewPieces[j])))
			{
				view.HoverPieceIndex = j;
				break;
			}
		}
	}

	public ClickOutcome Click()
	{
		if (aim == null)
		{
			return ClickOutcome.Ignored;
		}
		cache.Limit(settings.CallBudgetMs);
		if (!HasStarted)
		{
			if (aim.AimedFreePort == null)
			{
				return ClickOutcome.Ignored;
			}
			cache.Reset();
			checkedAt = Stopwatch.GetTimestamp();
			Save();
			state.Roots.Add(0);
			state.Nodes.Add(new RouteNode(aim.AimedFreePort.Centre, aim.AimedFreePort));
			state.Tip = 0;
			Changed();
			return ClickOutcome.Started;
		}
		if (StartsRoute)
		{
			Save();
			state.Roots.Add(state.Nodes.Count);
			state.Nodes.Add(new RouteNode(aim.AimedFreePort.Centre, aim.AimedFreePort));
			state.Tip = state.Nodes.Count - 1;
			Changed();
			return ClickOutcome.Started;
		}
		if (state.Tip.HasValue)
		{
			PortRef aimedFreePort = aim.AimedFreePort;
			if ((object)aimedFreePort != null && !UsedPort(aimedFreePort))
			{
				if (join == null)
				{
					Draw();
					return ClickOutcome.Rejected;
				}
				Save();
				state = join;
				Changed();
				return ClickOutcome.EndedAtPort;
			}
		}
		Vec3? vec = hover;
		if (vec.HasValue)
		{
			Vec3 h = vec.GetValueOrDefault();
			if (state.Tip.HasValue && !aim.NewRouteModifier)
			{
				if (join == null)
				{
					Draw();
					return ClickOutcome.Rejected;
				}
				Save();
				state = join;
				Changed();
				return ClickOutcome.JoinedRoute;
			}
			Save();
			int num = state.Nodes.FindIndex((RouteNode n) => Geometry.Near(n.P, h));
			if (num < 0)
			{
				int num2 = state.Legs.FindIndex((RouteLeg l) => Geometry.OnSegment(h, state.Nodes[l.A].P, state.Nodes[l.B].P));
				RouteLeg routeLeg = state.Legs[num2];
				num = state.Nodes.Count;
				state.Nodes.Add(new RouteNode(h));
				state.Legs[num2] = new RouteLeg(routeLeg.A, num, routeLeg.Owner);
				state.Legs.Insert(num2 + 1, new RouteLeg(num, routeLeg.B, routeLeg.Owner));
			}
			state.Tip = num;
			Changed();
			return ClickOutcome.BranchStarted;
		}
		int? tip = state.Tip;
		if (tip.HasValue)
		{
			int valueOrDefault = tip.GetValueOrDefault();
			vec = rubber;
			if (vec.HasValue)
			{
				Vec3 valueOrDefault2 = vec.GetValueOrDefault();
				Save();
				int count = state.Nodes.Count;
				state.Nodes.Add(new RouteNode(valueOrDefault2));
				state.Legs.Add(new RouteLeg(valueOrDefault, count, OwnerOf(state, valueOrDefault)));
				state.Tip = count;
				Changed();
				return ClickOutcome.LegCommitted;
			}
		}
		return ClickOutcome.Ignored;
	}

	public bool Undo()
	{
		if (undo.Count == 0)
		{
			return false;
		}
		cache.Limit(settings.CallBudgetMs);
		state = undo.Pop();
		if (state.Nodes.Count == 0)
		{
			cache.Reset();
		}
		Changed();
		return true;
	}

	private void Save()
	{
		undo.Push(state.Copy());
	}

	private void Changed()
	{
		cached = null;
		version++;
		if (aim != null)
		{
			Refresh();
		}
	}

	private static bool SamePort(PortRef a, PortRef b)
	{
		if (a.BlockKey == b.BlockKey)
		{
			return a.PortName == b.PortName;
		}
		return false;
	}

	private static int OwnerOf(RouteState s, int node)
	{
		if (s.Roots.Contains(node))
		{
			return node;
		}
		foreach (RouteLeg leg in s.Legs)
		{
			if ((leg.A == node || leg.B == node) && leg.Owner >= 0)
			{
				return leg.Owner;
			}
		}
		return -1;
	}

	private IEnumerable<Int3> FreeDirections(int node)
	{
		return FreeDirections(state, node);
	}

	private static IEnumerable<Int3> FreeDirections(RouteState state, int node)
	{
		RouteNode n = state.Nodes[node];
		if (n.Port != null)
		{
			if (state.Roots.Contains(node) && !state.Legs.Any((RouteLeg l) => l.A == node || l.B == node))
			{
				yield return n.Port.Facing;
			}
			yield break;
		}
		HashSet<Int3> used = (from l in state.Legs
			where l.A == node || l.B == node
			select Geometry.Direction(state.Nodes[(l.A == node) ? l.B : l.A].P - n.P)).ToHashSet();
		Int3[] axes = Geometry.Axes;
		foreach (Int3 @int in axes)
		{
			if (!used.Contains(@int))
			{
				yield return @int;
			}
		}
	}

	private Vec3? AxisPoint(AimInput a, int tip)
	{
		Vec3 p = state.Nodes[tip].P;
		Vec3 vec = p - a.RayOrigin;
		float length = a.RayDir.Length;
		if (length < 0.001f)
		{
			return null;
		}
		Vec3 vec2 = a.RayDir * (1f / length);
		List<(Int3, float, float)> list = new List<(Int3, float, float)>();
		foreach (Int3 item3 in FreeDirections(tip))
		{
			Vec3 vec3 = item3.ToVec3();
			float num = vec3.Dot(vec2);
			float num2 = vec3.Dot(vec);
			float num3 = vec2.Dot(vec);
			float num4 = 1f - num * num;
			float val = ((num4 < 1E-05f) ? Math.Max(Snap, 0f - num2) : ((num * num3 - num2) / num4));
			val = Math.Max(0f, val);
			float num5 = num3 + num * val;
			if (num5 < 0f)
			{
				val = 0f - num2;
				num5 = 0f;
			}
			val = Math.Max(0f, val);
			float item = (vec + vec3 * val - vec2 * num5).Length / Math.Max(1f, (vec + vec3 * val).Length);
			list.Add((item3, val, item));
		}
		List<(Int3, float, float)> list2 = list.OrderBy(((Int3 Axis, float Raw, float Miss) c) => c.Miss).ToList();
		(int, int) tuple = (version, tip);
		(int, int)? tuple2 = lockTip;
		(int, int) tuple3 = tuple;
		bool hasValue = tuple2.HasValue;
		if (!hasValue)
		{
			goto IL_021d;
		}
		if (hasValue)
		{
			(int, int) valueOrDefault = tuple2.GetValueOrDefault();
			if (valueOrDefault.Item1 != tuple3.Item1 || valueOrDefault.Item2 != tuple3.Item2)
			{
				goto IL_021d;
			}
		}
		goto IL_0236;
		IL_0236:
		Int3? @int = lockAxis;
		if (@int.HasValue)
		{
			Int3 held = @int.GetValueOrDefault();
			if (list2.Count > 1 && list2[0].Item1 != held)
			{
				int num6 = list2.FindIndex(((Int3 Axis, float Raw, float Miss) c) => c.Axis == held);
				if (num6 > 0 && !(list2[0].Item3 < 0.6f * list2[num6].Item3))
				{
					(Int3, float, float) item2 = list2[num6];
					list2.RemoveAt(num6);
					list2.Insert(0, item2);
				}
			}
		}
		foreach (var item4 in list2)
		{
			Vec3 vec4 = item4.Item1.ToVec3();
			float num7 = Math.Max(Snap, settings.MaxLegCells);
			float value = MathF.Round(item4.Item2 / (float)Snap, MidpointRounding.AwayFromZero) * (float)Snap;
			@int = lockAxis;
			var (int2, _, _) = item4;
			if (@int.HasValue && @int.GetValueOrDefault() == int2 && MathF.Abs(item4.Item2 - lockSnapped) <= 0.6f * (float)Snap)
			{
				value = lockSnapped;
			}
			value = Math.Clamp(value, Snap, num7);
			float max = Math.Min(num7, Math.Max(value, MathF.Ceiling(item4.Item2 + Math.Max(0f, settings.AlignSnapCells))));
			float num8 = cache.FreeLength(p, item4.Item1, max);
			float num9 = TerrainLength(a, p, vec4, max);
			float num10 = Math.Min(num8, num9);
			string text = ((num8 <= num9) ? "block" : "terrain");
			if (num10 < (float)Snap)
			{
				if (axisHint.Length == 0)
				{
					axisHint = $"Blocked {Geometry.DirectionName(item4.Item1)} - {num10 / 4f:0.##} m free";
				}
				continue;
			}
			float num11 = Math.Min(value, MathF.Floor(num10 / (float)Snap) * (float)Snap);
			float num12 = float.PositiveInfinity;
			using (Prof.Section("ctl.align"))
			{
				foreach (PortRef alignmentPort in AlignmentPorts)
				{
					int num13 = item4.Item1.Dot(alignmentPort.Facing);
					float num14;
					if (num13 == 0)
					{
						num14 = MathF.Round((alignmentPort.Centre - p).Dot(vec4), MidpointRounding.AwayFromZero);
					}
					else
					{
						float num15 = (p - alignmentPort.Centre).Dot(alignmentPort.Facing.ToVec3());
						float num16 = ((num13 > 0) ? Math.Max(1f, MathF.Ceiling(0f - num15)) : 1f);
						float num17 = ((num13 < 0) ? Math.Min(MathF.Floor(num10), MathF.Floor(num15)) : MathF.Floor(num10));
						if (num16 > num17)
						{
							continue;
						}
						num14 = Math.Clamp(MathF.Round(item4.Item2, MidpointRounding.AwayFromZero), num16, num17);
					}
					float num18 = MathF.Abs(num14 - item4.Item2);
					if (!(num14 < 1f) && !(num14 > num10) && !(num18 > Math.Max(0f, settings.AlignSnapCells)) && !(num18 >= num12) && AlignedClear(p + vec4 * num14, alignmentPort))
					{
						num11 = num14;
						num12 = num18;
					}
				}
			}
			if (num12 == float.PositiveInfinity)
			{
				float num19 = float.PositiveInfinity;
				int axis = ((item4.Item1.X == 0) ? ((item4.Item1.Y != 0) ? 1 : 2) : 0);
				for (int num20 = 0; num20 < state.Nodes.Count; num20++)
				{
					if (num20 == tip)
					{
						continue;
					}
					Vec3 p2 = state.Nodes[num20].P;
					float num21 = MathF.Round((p2 - p).Dot(vec4), MidpointRounding.AwayFromZero);
					float num22 = MathF.Abs(num21 - item4.Item2);
					if (!(num21 < 1f) && !(num21 > num10) && !(num22 > Math.Max(0f, settings.AlignSnapCells)) && !(num22 >= num19))
					{
						Vec3 vec5 = p + vec4 * num21;
						if (!(MathF.Abs(Geometry.Component(vec5, axis) - Geometry.Component(p2, axis)) > 0.01f) && !Geometry.Near(vec5, p2))
						{
							num11 = num21;
							num19 = num22;
							levelHint = $" - level with node {num20 + 1}";
						}
					}
				}
			}
			if (value > num10)
			{
				stopReason = " (stopped at " + text + ")";
			}
			lockAxis = item4.Item1;
			lockSnapped = value;
			return p + vec4 * num11;
		}
		return null;
		IL_021d:
		lockTip = tuple;
		lockAxis = null;
		goto IL_0236;
	}

	private static float TerrainLength(AimInput a, Vec3 start, Vec3 direction, float max)
	{
		float num = a.TerrainFreeLength?.Invoke(start, direction, max) ?? max;
		if (!float.IsFinite(num))
		{
			if (!(num > 0f))
			{
				return 0f;
			}
			return max;
		}
		return Math.Clamp(num, 0f, max);
	}

	private bool ClearRun(Vec3 end, PortRef port)
	{
		if (alignClearVersion != version || alignClearEpoch != epoch)
		{
			alignClear.Clear();
			alignClearVersion = version;
			alignClearEpoch = epoch;
		}
		(Vec3, long, string) key = (end, port.BlockKey, port.PortName);
		if (alignClear.TryGetValue(key, out var value))
		{
			return value;
		}
		Int3 axis = -port.Facing;
		float num = (end - port.Centre).Dot(port.Facing.ToVec3());
		bool flag = num <= 0.01f || cache.FreeLength(end, axis, num) >= num;
		if (flag && aim?.TerrainFreeLength != null && num > 0.01f)
		{
			flag = TerrainLength(aim, end, axis.ToVec3(), num) >= num;
		}
		return alignClear[key] = flag;
	}

	private bool AlignedClear(Vec3 end, PortRef port)
	{
		if (!Aligned(end, port))
		{
			return false;
		}
		try
		{
			return ClearRun(end, port);
		}
		catch (OutOfBudget)
		{
			return false;
		}
	}

	private static bool Aligned(Vec3 end, PortRef port)
	{
		Vec3 vec = end - port.Centre;
		Vec3 vec2 = port.Facing.ToVec3();
		if (vec.Dot(vec2) < 0f)
		{
			return false;
		}
		Vec3 vec3 = vec - vec2 * vec.Dot(vec2);
		if (MathF.Abs(vec3.X) <= 0.01f && MathF.Abs(vec3.Y) <= 0.01f)
		{
			return MathF.Abs(vec3.Z) <= 0.01f;
		}
		return false;
	}

	private void FindHover(AimInput a)
	{
		float num = Math.Max(0f, settings.BranchPickPixels);
		num *= num;
		foreach (RouteLeg leg in state.Legs)
		{
			Vec3 p = state.Nodes[leg.A].P;
			Vec3 p2 = state.Nodes[leg.B].P;
			float length = (p2 - p).Length;
			Vec3 vec = Geometry.Direction(p2 - p).ToVec3();
			for (int i = 0; i <= (int)MathF.Ceiling(length / (float)Snap); i++)
			{
				Vec3 vec2 = p + vec * Math.Min(i * Snap, length);
				int? tip = state.Tip;
				if (tip.HasValue)
				{
					int valueOrDefault = tip.GetValueOrDefault();
					if (Geometry.Near(vec2, state.Nodes[valueOrDefault].P))
					{
						continue;
					}
				}
				Vec2? vec3 = a.ToScreen(vec2);
				if (vec3.HasValue)
				{
					float num2 = vec3.Value.X - a.Crosshair.X;
					float num3 = vec3.Value.Y - a.Crosshair.Y;
					float num4 = num2 * num2 + num3 * num3;
					if (num4 <= num)
					{
						num = num4;
						hover = vec2;
					}
				}
			}
		}
	}

	private bool UsedPort(PortRef p)
	{
		return state.Nodes.Any((RouteNode n) => n.Port != null && SamePort(n.Port, p));
	}

	private void UpdatePreview()
	{
		bool tentative = false;
		FitPlan fitPlan;
		int valueOrDefault;
		Vec3 valueOrDefault2;
		(int, int, Vec3) tuple;
		if (!HasStarted)
		{
			fitPlan = Empty;
		}
		else if (join != null && joinPlan != null)
		{
			fitPlan = joinPlan;
			tentative = true;
		}
		else if (Targeting)
		{
			fitPlan = (joinPending ? null : (cached ?? shown));
		}
		else
		{
			if (!hover.HasValue)
			{
				int? tip = state.Tip;
				if (tip.HasValue)
				{
					valueOrDefault = tip.GetValueOrDefault();
					Vec3? vec = rubber;
					if (vec.HasValue)
					{
						valueOrDefault2 = vec.GetValueOrDefault();
						tuple = (epoch, version, valueOrDefault2);
						(int, int, Vec3)? tuple2 = tentativeKey;
						(int, int, Vec3) tuple3 = tuple;
						bool hasValue = tuple2.HasValue;
						if (hasValue)
						{
							if (hasValue)
							{
								(int, int, Vec3) valueOrDefault3 = tuple2.GetValueOrDefault();
								if (valueOrDefault3.Item1 != tuple3.Item1 || valueOrDefault3.Item2 != tuple3.Item2 || valueOrDefault3.Item3 != tuple3.Item3)
								{
									goto IL_012c;
								}
							}
							if (tentativePlan != null)
							{
								goto IL_01ca;
							}
						}
						goto IL_012c;
					}
				}
			}
			fitPlan = cached ?? shown;
		}
		goto IL_01e6;
		IL_012c:
		RouteState routeState = state.Copy();
		int count = routeState.Nodes.Count;
		routeState.Nodes.Add(new RouteNode(valueOrDefault2));
		routeState.Legs.Add(new RouteLeg(valueOrDefault, count, OwnerOf(state, valueOrDefault)));
		routeState.Tip = count;
		try
		{
			tentativePlan = RouteFitter.Calculate(routeState, catalog, cache, (cached != null) ? shownState : null, cached);
			tentativeKey = tuple;
		}
		catch (OutOfBudget)
		{
			return;
		}
		goto IL_01ca;
		IL_01e6:
		if (fitPlan != null)
		{
			Publish(fitPlan, tentative);
		}
		return;
		IL_01ca:
		fitPlan = tentativePlan;
		tentative = true;
		goto IL_01e6;
	}

	private void Publish(FitPlan plan, bool tentative)
	{
		FitPlan fitPlan = (tentative ? cached : null);
		if (previewToken != null && plan == publishedPlan && fitPlan == publishedBase && tentative == previewTentative)
		{
			return;
		}
		publishedPlan = plan;
		publishedBase = fitPlan;
		IReadOnlyList<PlannedPiece> first = plan.Result.Pieces;
		if (fitPlan != null && fitPlan != plan)
		{
			HashSet<PlannedPiece> hashSet = new HashSet<PlannedPiece>(plan.Result.Pieces);
			List<PlannedPiece> list = new List<PlannedPiece>(plan.Result.Pieces.Count);
			foreach (PlannedPiece piece in fitPlan.Result.Pieces)
			{
				if (hashSet.Remove(piece))
				{
					list.Add(piece);
				}
			}
			foreach (PlannedPiece piece2 in plan.Result.Pieces)
			{
				if (hashSet.Remove(piece2))
				{
					list.Add(piece2);
				}
			}
			first = list;
		}
		bool flag = plan.Result.Problems.Count > 0;
		if (previewToken == null || flag != previewProblems || tentative != previewTentative || !first.SequenceEqual(previewPieces))
		{
			previewToken = new object();
		}
		previewPieces = first;
		previewProblems = flag;
		previewTentative = tentative;
	}

	private static bool SlabHit(float o, float d, float lo, float hi, ref float t0, ref float t1)
	{
		if (MathF.Abs(d) < 1E-06f)
		{
			if (o >= lo)
			{
				return o <= hi;
			}
			return false;
		}
		float num = (lo - o) / d;
		float num2 = (hi - o) / d;
		if (num > num2)
		{
			float num3 = num2;
			num2 = num;
			num = num3;
		}
		t0 = Math.Max(t0, num);
		t1 = Math.Min(t1, num2);
		return t0 <= t1;
	}

	private void FindPieceHover(AimInput a, FitPlan plan)
	{
		float length = a.RayDir.Length;
		if (length < 0.001f)
		{
			return;
		}
		Vec3 rayOrigin = a.RayOrigin;
		Vec3 vec = a.RayDir * (1f / length);
		List<PlannedPiece> pieces = plan.Result.Pieces;
		int num = -1;
		float num2 = float.MaxValue;
		for (int i = 0; i < pieces.Count; i++)
		{
			(Int3 Min, Int3 Max) tuple = Geometry.Box(pieces[i]);
			Int3 item = tuple.Min;
			Int3 item2 = tuple.Max;
			float t = 0f;
			float t2 = float.MaxValue;
			if (SlabHit(rayOrigin.X, vec.X, (float)item.X - 0.5f, (float)item2.X + 0.5f, ref t, ref t2) && SlabHit(rayOrigin.Y, vec.Y, (float)item.Y - 0.5f, (float)item2.Y + 0.5f, ref t, ref t2) && SlabHit(rayOrigin.Z, vec.Z, (float)item.Z - 0.5f, (float)item2.Z + 0.5f, ref t, ref t2) && t < num2)
			{
				num2 = t;
				num = i;
			}
		}
		if (num >= 0)
		{
			Vec3? vec2 = rubber;
			if (vec2.HasValue)
			{
				Vec3 valueOrDefault = vec2.GetValueOrDefault();
				Vec3 vec3 = valueOrDefault - rayOrigin;
				float num3 = vec3.Dot(vec);
				if ((vec3 - vec * num3).Length < 2f && num3 + 3f <= num2)
				{
					return;
				}
			}
		}
		if (num >= 0)
		{
			Vec3? vec2 = BranchPoint(plan, num, rayOrigin, vec);
			if (vec2.HasValue)
			{
				Vec3 valueOrDefault2 = vec2.GetValueOrDefault();
				hover = valueOrDefault2;
				hoverPiece = num;
				hoverName = pieces[num].Def.Name;
			}
		}
	}

	private bool IllegalBranch(Vec3 q)
	{
		foreach (RouteNode node in state.Nodes)
		{
			if (node.Port != null && Geometry.Near(node.P, q))
			{
				return true;
			}
		}
		int? tip = state.Tip;
		if (tip.HasValue)
		{
			int valueOrDefault = tip.GetValueOrDefault();
			return Geometry.Near(state.Nodes[valueOrDefault].P, q);
		}
		return false;
	}

	private Vec3? BranchPoint(FitPlan plan, int index, Vec3 o, Vec3 r)
	{
		int num = plan.PieceNodes[index];
		if (num >= 0)
		{
			if (!(state.Nodes[num].Port == null))
			{
				return null;
			}
			return state.Nodes[num].P;
		}
		RouteLeg routeLeg = state.Legs[plan.PieceLegs[index][0]];
		Vec3 p = state.Nodes[routeLeg.A].P;
		Vec3 v = state.Nodes[routeLeg.B].P - p;
		float length = v.Length;
		Vec3 vec = Geometry.Direction(v).ToVec3();
		float num2 = vec.Dot(r);
		float num3 = vec.Dot(p - o);
		float num4 = r.Dot(p - o);
		float num5 = 1f - num2 * num2;
		float value = ((num5 < 1E-05f) ? (length * 0.5f) : ((num2 * num4 - num3) / num5));
		(Int3 Min, Int3 Max) tuple = Geometry.Box(plan.Result.Pieces[index]);
		Int3 item = tuple.Min;
		Int3 item2 = tuple.Max;
		int num6 = ((vec.X == 0f) ? ((vec.Y != 0f) ? 1 : 2) : 0);
		float num7 = Geometry.Component(vec, num6);
		float num8 = Geometry.Component(p, num6);
		float num9 = (float)(num6 switch
		{
			1 => item.Y, 
			0 => item.X, 
			_ => item.Z, 
		}) - 0.5f;
		float num10 = (float)(num6 switch
		{
			1 => item2.Y, 
			0 => item2.X, 
			_ => item2.Z, 
		}) + 0.5f;
		float num11 = Math.Max(0f, (num7 > 0f) ? (num9 - num8) : (num8 - num10));
		float max = Math.Max(num11, Math.Min(length, (num7 > 0f) ? (num10 - num8) : (num8 - num9)));
		value = Math.Clamp(value, num11, max);
		value = Math.Clamp(MathF.Round(value / (float)Snap, MidpointRounding.AwayFromZero) * (float)Snap, 0f, length);
		for (int i = 0; (float)(i * Snap) <= length + 0.01f; i++)
		{
			for (int j = 0; j < ((i == 0) ? 1 : 2); j++)
			{
				float num12 = value + (float)(((j == 0) ? i : (-i)) * Snap);
				if (!(num12 < 0f) && !(num12 > length))
				{
					Vec3 vec2 = p + vec * num12;
					if (!IllegalBranch(vec2))
					{
						return vec2;
					}
				}
			}
		}
		return null;
	}

	private void FindJoin(PortRef port, int tip, JoinKey key)
	{
		if (state.Nodes.Any((RouteNode n) => n.Port != null && SamePort(n.Port, port)))
		{
			rejection = "Port already used";
			return;
		}
		if (this.joinWork == null || this.joinWork.Key != key)
		{
			this.joinWork = PlanJoin(port, tip, key);
		}
		JoinWork joinWork = this.joinWork;
		while (joinWork.Next < joinWork.Ranked.Count)
		{
			cache.Checkpoint();
			FitPlan fitPlan = RouteFitter.Calculate(joinWork.Ranked[joinWork.Next].Trial, catalog, cache, (cached != null) ? shownState : null, cached);
			if (fitPlan.Result.Ok)
			{
				join = joinWork.Ranked[joinWork.Next].Trial;
				joinFirst = joinWork.Ranked[joinWork.Next].First;
				joinPlan = fitPlan;
				break;
			}
			joinWork.Reason = fitPlan.Result.Problems.FirstOrDefault() ?? joinWork.Reason;
			joinWork.Next++;
		}
		if (join == null)
		{
			rejection = "Cannot join: " + joinWork.Reason;
		}
	}

	private JoinWork PlanJoin(PortRef port, int tip, JoinKey key)
	{
		float num = RouteFitter.MaximumReach(catalog);
		IEnumerable<float> enumerable = new float[4]
		{
			0f,
			MathF.Ceiling(num),
			MathF.Ceiling(2f * num + 2f),
			MathF.Ceiling(2f * num + 2f) + (float)Snap
		}.Distinct();
		string reason = "No axis-aligned entry fits the port";
		List<(RouteState, int, float, bool)> list = new List<(RouteState, int, float, bool)>();
		HashSet<string> hashSet = new HashSet<string>();
		foreach (float item3 in enumerable)
		{
			int[][] axisOrders = Geometry.AxisOrders;
			foreach (int[] obj in axisOrders)
			{
				List<Vec3> list2 = new List<Vec3>();
				Vec3 p = state.Nodes[tip].P;
				Vec3 vec = port.Centre + port.Facing.ToVec3() * item3;
				int[] array = obj;
				foreach (int num2 in array)
				{
					float num3 = Geometry.Component(vec - p, num2);
					if (!(MathF.Abs(num3) < 0.01f))
					{
						p += Geometry.Axes[num2 * 2].ToVec3() * num3;
						list2.Add(p);
					}
				}
				if (item3 > 0.01f)
				{
					list2.Add(port.Centre);
				}
				for (int num4 = list2.Count - 2; num4 >= 0; num4--)
				{
					Vec3 vec2 = ((num4 == 0) ? state.Nodes[tip].P : list2[num4 - 1]);
					if (Geometry.Direction(list2[num4] - vec2) == Geometry.Direction(list2[num4 + 1] - list2[num4]))
					{
						list2.RemoveAt(num4);
					}
				}
				if (list2.Count == 0)
				{
					continue;
				}
				Int3 value = Geometry.Direction(list2[0] - state.Nodes[tip].P);
				Vec3 vec3 = list2[list2.Count - 1];
				Vec3 vec4;
				if (list2.Count != 1)
				{
					vec4 = list2[list2.Count - 2];
				}
				else
				{
					vec4 = state.Nodes[tip].P;
				}
				Int3 @int = Geometry.Direction(vec3 - vec4);
				if (!FreeDirections(tip).Contains(value) || @int != -port.Facing || !hashSet.Add(string.Join("|", list2)))
				{
					continue;
				}
				RouteState routeState = state.Copy();
				int num5 = tip;
				foreach (Vec3 item4 in list2)
				{
					int count = routeState.Nodes.Count;
					routeState.Nodes.Add(new RouteNode(item4));
					routeState.Legs.Add(new RouteLeg(num5, count));
					num5 = count;
				}
				routeState.Nodes[num5] = new RouteNode(port.Centre, port);
				routeState.Tip = null;
				float item = list2.Zip(new Vec3[1] { state.Nodes[tip].P }.Concat(list2), (Vec3 b, Vec3 a) => (b - a).Length).Sum();
				bool item2 = true;
				Vec3 vec5 = state.Nodes[tip].P;
				foreach (Vec3 item5 in list2)
				{
					float length = (item5 - vec5).Length;
					if (cache.FreeLength(vec5, Geometry.Direction(item5 - vec5), length) < length)
					{
						item2 = false;
						break;
					}
					vec5 = item5;
				}
				list.Add((routeState, list2.Count, item, item2));
			}
		}
		List<((RouteState, int, float, bool), int)> list3 = (from t in list.Select(((RouteState Trial, int Legs, float Distance, bool Clear) c, int index) => (c: c, index: index))
			where t.c.Clear
			orderby t.c.Legs, t.c.Distance, t.index
			select t).Take(4).ToList();
		if (list3.Count == 0 && list.Count > 0)
		{
			list3.Add((list[list.Count - 1], list.Count - 1));
		}
		return new JoinWork
		{
			Key = key,
			Ranked = list3.Select((((RouteState Trial, int Legs, float Distance, bool Clear) c, int index) t) => (Trial: t.c.Trial, Count: state.Legs.Count)).ToList(),
			Reason = reason
		};
	}

	private void FindRouteJoin(Vec3 target, int tip, JoinKey key)
	{
		if (this.joinWork == null || this.joinWork.Key != key)
		{
			this.joinWork = PlanRouteJoin(target, tip, key);
		}
		JoinWork joinWork = this.joinWork;
		if (joinWork.Refusal != null)
		{
			rejection = joinWork.Refusal;
			return;
		}
		while (joinWork.Next < joinWork.Ranked.Count)
		{
			cache.Checkpoint();
			FitPlan fitPlan = RouteFitter.Calculate(joinWork.Ranked[joinWork.Next].Trial, catalog, cache, (cached != null) ? shownState : null, cached);
			if (fitPlan.Result.Ok)
			{
				join = joinWork.Ranked[joinWork.Next].Trial;
				joinFirst = joinWork.Ranked[joinWork.Next].First;
				joinPlan = fitPlan;
				break;
			}
			joinWork.Reason = fitPlan.Result.Problems.FirstOrDefault() ?? joinWork.Reason;
			joinWork.Next++;
		}
		if (join == null)
		{
			rejection = "Cannot connect: " + joinWork.Reason;
		}
	}

	private static bool Touch(Vec3 a1, Vec3 b1, Vec3 a2, Vec3 b2, out Vec3 lo, out Vec3 hi)
	{
		lo = new Vec3(Math.Max(Math.Min(a1.X, b1.X), Math.Min(a2.X, b2.X)), Math.Max(Math.Min(a1.Y, b1.Y), Math.Min(a2.Y, b2.Y)), Math.Max(Math.Min(a1.Z, b1.Z), Math.Min(a2.Z, b2.Z)));
		hi = new Vec3(Math.Min(Math.Max(a1.X, b1.X), Math.Max(a2.X, b2.X)), Math.Min(Math.Max(a1.Y, b1.Y), Math.Max(a2.Y, b2.Y)), Math.Min(Math.Max(a1.Z, b1.Z), Math.Max(a2.Z, b2.Z)));
		if (lo.X <= hi.X + 0.01f && lo.Y <= hi.Y + 0.01f)
		{
			return lo.Z <= hi.Z + 0.01f;
		}
		return false;
	}

	private static float Gap(Vec3 a1, Vec3 b1, Vec3 a2, Vec3 b2)
	{
		float num = G(a1.X, b1.X, a2.X, b2.X);
		float num2 = G(a1.Y, b1.Y, a2.Y, b2.Y);
		float num3 = G(a1.Z, b1.Z, a2.Z, b2.Z);
		return MathF.Sqrt(num * num + num2 * num2 + num3 * num3);
		static float G(float p1, float q1, float p2, float q2)
		{
			return Math.Max(0f, Math.Max(Math.Min(p2, q2) - Math.Max(p1, q1), Math.Min(p1, q1) - Math.Max(p2, q2)));
		}
	}

	private JoinWork PlanRouteJoin(Vec3 target, int tip, JoinKey key)
	{
		JoinWork joinWork = new JoinWork
		{
			Key = key,
			Reason = "No axis-aligned path reaches that point"
		};
		Vec3 p = state.Nodes[tip].P;
		if (Geometry.Near(target, p))
		{
			joinWork.Refusal = "Cannot connect: that is the tip you are drawing from";
			return joinWork;
		}
		if (state.Legs.Any((RouteLeg l) => (l.A == tip || l.B == tip) && Geometry.OnSegment(target, state.Nodes[l.A].P, state.Nodes[l.B].P)))
		{
			joinWork.Refusal = "Cannot connect: that is on the leg you are drawing from";
			return joinWork;
		}
		RouteState w = state.Copy();
		int owner = OwnerOf(state, tip);
		int tn = w.Nodes.FindIndex((RouteNode n) => Geometry.Near(n.P, target));
		if (tn >= 0 && w.Nodes[tn].Port != null)
		{
			joinWork.Refusal = "Cannot connect: that is a port";
			return joinWork;
		}
		if (tn < 0)
		{
			int num = w.Legs.FindIndex((RouteLeg l) => Geometry.OnSegment(target, w.Nodes[l.A].P, w.Nodes[l.B].P));
			if (num < 0)
			{
				joinWork.Refusal = "Cannot connect: no route there";
				return joinWork;
			}
			RouteLeg routeLeg = w.Legs[num];
			tn = w.Nodes.Count;
			w.Nodes.Add(new RouteNode(target));
			w.Legs[num] = new RouteLeg(routeLeg.A, tn, routeLeg.Owner);
			w.Legs.Add(new RouteLeg(tn, routeLeg.B, routeLeg.Owner));
		}
		Int3[] array = FreeDirections(w, tn).ToArray();
		if (array.Length == 0)
		{
			joinWork.Refusal = "Cannot connect: nothing can attach there";
			return joinWork;
		}
		Vec3 p2 = w.Nodes[tn].P;
		HashSet<Int3> hashSet = FreeDirections(w, tip).ToHashSet();
		int first = w.Legs.Count;
		float num2 = RouteFitter.MaximumReach(catalog);
		IEnumerable<float> enumerable = new float[5]
		{
			2f,
			4f,
			MathF.Ceiling(num2),
			MathF.Ceiling(2f * num2 + 2f),
			MathF.Ceiling(2f * num2 + 2f) + (float)Snap
		}.Distinct();
		List<(List<Vec3>, float, bool, bool)> list = new List<(List<Vec3>, float, bool, bool)>();
		int num3;
		if (owner >= 0)
		{
			PortRef? port = w.Nodes[owner].Port;
			if ((object)port != null && port.Size == PipeSize.Large)
			{
				num3 = 6;
				goto IL_0307;
			}
		}
		num3 = 2;
		goto IL_0307;
		IL_0307:
		float num4 = num3;
		HashSet<string> hashSet2 = new HashSet<string>();
		foreach (float item2 in enumerable)
		{
			Int3[] array2 = array;
			for (int num5 = 0; num5 < array2.Length; num5++)
			{
				Int3 @int = array2[num5];
				int[][] axisOrders = Geometry.AxisOrders;
				foreach (int[] obj in axisOrders)
				{
					List<Vec3> list2 = new List<Vec3>();
					Vec3 vec = p;
					Vec3 vec2 = p2 + @int.ToVec3() * item2;
					int[] array3 = obj;
					foreach (int num8 in array3)
					{
						float num9 = Geometry.Component(vec2 - vec, num8);
						if (!(MathF.Abs(num9) < 0.01f))
						{
							vec += Geometry.Axes[num8 * 2].ToVec3() * num9;
							list2.Add(vec);
						}
					}
					list2.Add(p2);
					for (int num10 = list2.Count - 2; num10 >= 0; num10--)
					{
						Vec3 vec3 = ((num10 == 0) ? p : list2[num10 - 1]);
						if (Geometry.Direction(list2[num10] - vec3) == Geometry.Direction(list2[num10 + 1] - list2[num10]))
						{
							list2.RemoveAt(num10);
						}
					}
					Int3 item = Geometry.Direction(list2[0] - p);
					Vec3 vec4;
					if (list2.Count != 1)
					{
						vec4 = list2[list2.Count - 2];
					}
					else
					{
						vec4 = p;
					}
					Int3 int2 = Geometry.Direction(p2 - vec4);
					if (!hashSet.Contains(item) || int2 != -@int || !hashSet2.Add(string.Join("|", list2)))
					{
						continue;
					}
					bool flag = false;
					for (int num11 = 0; num11 < list2.Count; num11++)
					{
						if (flag)
						{
							break;
						}
						Vec3 vec5 = ((num11 == 0) ? p : list2[num11 - 1]);
						Vec3 b = list2[num11];
						foreach (RouteLeg item3 in w.Legs.Take(first))
						{
							if (Touch(vec5, b, w.Nodes[item3.A].P, w.Nodes[item3.B].P, out var lo, out var hi) && (!((hi - lo).Length < 0.02f) || ((num11 != 0 || !Geometry.Near(lo, p)) && (num11 != list2.Count - 1 || !Geometry.Near(lo, p2)))))
							{
								flag = true;
								break;
							}
						}
						for (int num12 = 0; num12 < num11; num12++)
						{
							if (flag)
							{
								break;
							}
							Vec3 a = ((num12 == 0) ? p : list2[num12 - 1]);
							if (Touch(vec5, b, a, list2[num12], out var lo2, out var hi2) && (num12 != num11 - 1 || !((hi2 - lo2).Length < 0.02f) || !Geometry.Near(lo2, vec5)))
							{
								flag = true;
							}
						}
					}
					if (flag)
					{
						continue;
					}
					bool flag2 = false;
					for (int num13 = 0; num13 < list2.Count; num13++)
					{
						if (flag2)
						{
							break;
						}
						Vec3 a2 = ((num13 == 0) ? p : list2[num13 - 1]);
						Vec3 b2 = list2[num13];
						foreach (RouteLeg item4 in w.Legs.Take(first))
						{
							if ((num13 != 0 || (item4.A != tip && item4.B != tip)) && (num13 != list2.Count - 1 || (item4.A != tn && item4.B != tn)) && Gap(a2, b2, w.Nodes[item4.A].P, w.Nodes[item4.B].P) < num4)
							{
								flag2 = true;
								break;
							}
						}
					}
					float num14 = 0f;
					bool flag3 = true;
					Vec3 vec6 = p;
					foreach (Vec3 item5 in list2)
					{
						float length = (item5 - vec6).Length;
						num14 += length;
						if (flag3 && cache.FreeLength(vec6, Geometry.Direction(item5 - vec6), length) < length)
						{
							flag3 = false;
						}
						vec6 = item5;
					}
					list.Add((list2, num14, flag3, flag2));
				}
			}
		}
		List<((List<Vec3>, float, bool, bool), int)> list3 = (from t in list.Select(((List<Vec3> Points, float Distance, bool Clear, bool Crowded) c, int index) => (c: c, index: index))
			where t.c.Clear
			orderby t.c.Crowded, t.c.Points.Count, t.c.Distance, t.index
			select t).Take(8).ToList();
		if (list3.Count == 0 && list.Count > 0)
		{
			list3.Add((list[list.Count - 1], list.Count - 1));
		}
		joinWork.Ranked = list3.Select((((List<Vec3> Points, float Distance, bool Clear, bool Crowded) c, int index) t) =>
		{
			RouteState routeState = w.Copy();
			int a3 = tip;
			for (int i = 0; i < t.c.Points.Count - 1; i++)
			{
				int count = routeState.Nodes.Count;
				routeState.Nodes.Add(new RouteNode(t.c.Points[i]));
				routeState.Legs.Add(new RouteLeg(a3, count, owner));
				a3 = count;
			}
			routeState.Legs.Add(new RouteLeg(a3, tn, owner));
			routeState.Tip = null;
			return (trial: routeState, first: first);
		}).ToList();
		return joinWork;
	}

	private void Draw()
	{
		view.Segments.Clear();
		view.Markers.Clear();
		view.AlignedPorts.Clear();
		if (!HasStarted)
		{
			PortRef portRef = aim?.AimedFreePort;
			if ((object)portRef != null)
			{
				view.Markers.Add(new ViewMarker(portRef.Centre, MarkerStyle.StartPort));
			}
			view.Status = "Aim at a free port - LMB place - click route to connect (Shift: branch) - RMB build - Backspace undo - Esc cancel";
			return;
		}
		FitPlan plan = Plan;
		bool pending = Pending;
		for (int i = 0; i < state.Legs.Count; i++)
		{
			RouteLeg routeLeg = state.Legs[i];
			PipeSize pipeSize = ((i < plan.Sizes.Length) ? plan.Sizes[i] : Forest.Analyze(state).RootSize(state, i));
			SegmentStyle segmentStyle = (plan.BadLegs.Contains(i) ? SegmentStyle.Blocked : ((pipeSize != PipeSize.Large) ? SegmentStyle.CommittedSmall : SegmentStyle.CommittedLarge));
			view.Segments.Add(new ViewSegment(state.Nodes[routeLeg.A].P, state.Nodes[routeLeg.B].P, segmentStyle));
			if (segmentStyle == SegmentStyle.Blocked)
			{
				view.Markers.Add(new ViewMarker((state.Nodes[routeLeg.A].P + state.Nodes[routeLeg.B].P) * 0.5f, MarkerStyle.Invalid));
			}
		}
		foreach (RouteNode node in state.Nodes)
		{
			view.Markers.Add(new ViewMarker(node.P, MarkerStyle.Node));
		}
		foreach (int root in state.Roots)
		{
			view.Markers.Add(new ViewMarker(state.Nodes[root].P, MarkerStyle.StartPort));
		}
		for (int j = 0; j < state.Nodes.Count; j++)
		{
			if (state.Nodes[j].Port != null && !state.Roots.Contains(j))
			{
				view.Markers.Add(new ViewMarker(state.Nodes[j].P, MarkerStyle.TargetPort));
			}
		}
		int? tip = state.Tip;
		if (tip.HasValue)
		{
			int valueOrDefault = tip.GetValueOrDefault();
			view.Markers.Add(new ViewMarker(state.Nodes[valueOrDefault].P, MarkerStyle.Tip));
		}
		bool targeting = Targeting;
		string text = ((!state.Tip.HasValue) ? "LMB a free port: new route - click a piece to branch - RMB build" : "Idle - click route to branch");
		if (StartsRoute)
		{
			view.Markers.Add(new ViewMarker(aim.AimedFreePort.Centre, MarkerStyle.StartPort));
			text = ((!state.Tip.HasValue) ? "LMB: new route here - click a piece to branch - RMB build" : "New route here");
		}
		if (targeting)
		{
			view.Markers.Add(new ViewMarker(aim.AimedFreePort.Centre, MarkerStyle.TargetPort));
			if (join != null)
			{
				foreach (RouteLeg item in join.Legs.Skip(joinFirst))
				{
					view.Segments.Add(new ViewSegment(join.Nodes[item.A].P, join.Nodes[item.B].P, SegmentStyle.AutoJoin));
				}
			}
			else
			{
				view.Markers.Add(new ViewMarker(aim.AimedFreePort.Centre, MarkerStyle.Invalid));
			}
			text = ((join != null) ? "Auto-join" : rejection) + " - Shift+LMB: new route here";
		}
		else if (!StartsRoute)
		{
			Vec3? vec = hover;
			if (vec.HasValue)
			{
				Vec3 valueOrDefault2 = vec.GetValueOrDefault();
				view.Markers.Add(new ViewMarker(valueOrDefault2, MarkerStyle.HoverNode));
				string text2 = ((hoverName.Length > 0) ? hoverName : "route");
				if (state.Tip.HasValue && !aim.NewRouteModifier)
				{
					if (join != null)
					{
						foreach (RouteLeg item2 in join.Legs.Skip(joinFirst))
						{
							view.Segments.Add(new ViewSegment(join.Nodes[item2.A].P, join.Nodes[item2.B].P, SegmentStyle.AutoJoin));
						}
						text = "Connect to " + text2 + " - Shift+LMB: branch from here";
					}
					else if (joinPending || rejection.Length == 0)
					{
						text = "LMB: connect here - Shift+LMB: branch from here";
					}
					else
					{
						view.Markers.Add(new ViewMarker(valueOrDefault2, MarkerStyle.Invalid));
						text = rejection + " - Shift+LMB: branch from here";
					}
				}
				else
				{
					text = ((hoverName.Length > 0) ? ("Branch from " + hoverName) : "Branch here");
				}
			}
			else
			{
				tip = state.Tip;
				if (tip.HasValue)
				{
					int valueOrDefault3 = tip.GetValueOrDefault();
					vec = rubber;
					if (vec.HasValue)
					{
						Vec3 r = vec.GetValueOrDefault();
						view.Segments.Add(new ViewSegment(state.Nodes[valueOrDefault3].P, r, SegmentStyle.RubberBand));
						text = $"Leg {(r - state.Nodes[valueOrDefault3].P).Length / 4f:0.##} m {Geometry.DirectionName(Geometry.Direction(r - state.Nodes[valueOrDefault3].P))}" + stopReason + levelHint;
						foreach (PortRef item3 in AlignmentPorts.Where((PortRef p) => AlignedClear(r, p)))
						{
							view.AlignedPorts.Add(item3);
							view.Segments.Add(new ViewSegment(r, item3.Centre, SegmentStyle.Guide));
							view.Markers.Add(new ViewMarker(item3.Centre, MarkerStyle.Aligned));
						}
						if (view.AlignedPorts.Count > 0)
						{
							text += $" - aligned with {view.AlignedPorts.Count} port(s)";
						}
						goto IL_08cf;
					}
				}
				if (state.Tip.HasValue && axisHint.Length > 0)
				{
					text = axisHint;
				}
			}
		}
		goto IL_08cf;
		IL_08cf:
		view.Status = $"{text} - {(pending ? "checking route... " : "")}{plan.Result.Pieces.Count} pieces - {plan.Result.Problems.Count} problems" + ((plan.Result.Problems.Count > 0) ? (": " + string.Join("; ", plan.Result.Problems)) : "") + " - LMB place - click route to connect (Shift: branch) - RMB build - Backspace undo - Esc cancel";
	}
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SE2ConveyorSketch.Sketch;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class Overlay
{
	private sealed class PathSlot
	{
		public required Path Path;

		public bool Visible;

		public int Hash;

		public StreamGeometry? Geo;
	}

	private sealed class LinePath
	{
		public required PathSlot[] Slots;

		public required SegmentStyle[] Styles;
	}

	private static double _w = 1920.0;

	private static double _h = 1080.0;

	public static volatile bool Paused;

	public static volatile bool HideCommitted;

	private const SegmentStyle HoverLeg = (SegmentStyle)100;

	private const SegmentStyle HoverBox = (SegmentStyle)101;

	private const MarkerStyle HoverGhost = (MarkerStyle)15;

	private static readonly MarkerStyle[] AllMarkerStyles = Enum.GetValues(typeof(MarkerStyle)).Cast<MarkerStyle>().Append((MarkerStyle)15)
		.ToArray();

	private static readonly SegmentStyle[] AllSegmentStyles = Enum.GetValues(typeof(SegmentStyle)).Cast<SegmentStyle>().Append((SegmentStyle)100)
		.Append((SegmentStyle)101)
		.ToArray();

	private const int MaxSegments = 300;

	private const int ChunkSegments = 150;

	private const int ChunkSlots = 2;

	private const int MaxNodeMarkers = 20;

	private const float OffMargin = 30f;

	private const int MaxGuides = 3;

	private const long DynamicIntervalMs = 200L;

	private const float MovePx = 0.5f;

	private static OverlayFrame? _latest;

	private static int _posted;

	private static bool _firstDraw;

	private static bool _capLogged;

	private static volatile OverlayFrame? _lastSubmitted;

	private static long _lastSubmitMs;

	private static long _lastDynMs;

	public static int SkippedRate;

	public static int SkippedUnchanged;

	public static int Submitted;

	private static Grid? _root;

	private static Canvas? _canvas;

	private static Border? _statusBox;

	private static TextBlock? _hint;

	private static TextBlock? _dynamic;

	private static string _shownHint = "";

	private static string _shownDynamic = "";

	private static bool _rootVisible;

	private static double _canvasW = -1.0;

	private static double _canvasH = -1.0;

	private static readonly List<LinePath> _linePaths = new List<LinePath>();

	private static readonly PathSlot[]?[] _markerPaths = new PathSlot[16][];

	private static readonly List<ScreenSeg> _segTmp = new List<ScreenSeg>();

	private static readonly List<ScreenMark> _markTmp = new List<ScreenMark>();

	public static double Width => Volatile.Read(in _w);

	public static double Height => Volatile.Read(in _h);

	public static OverlayFrame Build(SketchView view, in ViewFrame vf, string hint, string dynamic, PlannedPiece? hoverPiece = null)
	{
		Vec3? tip = null;
		foreach (ViewMarker marker in view.Markers)
		{
			if (marker.Style == MarkerStyle.Tip)
			{
				tip = marker.P;
				break;
			}
		}
		if (!tip.HasValue)
		{
			foreach (ViewSegment segment in view.Segments)
			{
				if (segment.Style == SegmentStyle.RubberBand)
				{
					tip = segment.B;
					break;
				}
			}
		}
		HashSet<int> hashSet = Nearest(from t in view.Segments.Select((ViewSegment s, int i) => (s: s, i: i))
			where t.s.Style == SegmentStyle.Guide
			select t, ((ViewSegment s, int i) t) => Math.Min(Dist(t.s.A, tip), Dist(t.s.B, tip)), ((ViewSegment s, int i) t) => t.i);
		HashSet<int> hashSet2 = Nearest(from t in view.Markers.Select((ViewMarker m, int i) => (m: m, i: i))
			where t.m.Style == MarkerStyle.Aligned
			select t, ((ViewMarker m, int i) t) => Dist(t.m.P, tip), ((ViewMarker m, int i) t) => t.i);
		float maxX = (float)(vf.W * 2.0);
		float maxY = (float)(vf.H * 2.0);
		float num = (float)vf.W;
		float num2 = (float)vf.H;
		ViewSegment? viewSegment = null;
		if (HideCommitted && hoverPiece == null)
		{
			foreach (ViewMarker marker2 in view.Markers)
			{
				if (marker2.Style != MarkerStyle.HoverNode)
				{
					continue;
				}
				float num3 = 1f;
				foreach (ViewSegment segment2 in view.Segments)
				{
					if (segment2.Style == SegmentStyle.CommittedLarge || segment2.Style == SegmentStyle.CommittedSmall)
					{
						float num4 = PointSegment(marker2.P, segment2.A, segment2.B);
						if (num4 < num3)
						{
							num3 = num4;
							viewSegment = new ViewSegment(segment2.A, segment2.B, (SegmentStyle)100);
						}
					}
				}
				break;
			}
		}
		List<ViewSegment> list = new List<ViewSegment>();
		if (viewSegment.HasValue)
		{
			list.Add(viewSegment.Value);
		}
		if (hoverPiece != null)
		{
			Int3 @int = hoverPiece.Rotation.Apply(hoverPiece.Def.BoxMin) + hoverPiece.Origin;
			Int3 int2 = hoverPiece.Rotation.Apply(hoverPiece.Def.BoxMax) + hoverPiece.Origin;
			float num5 = (float)Math.Min(@int.X, int2.X) - 0.5f;
			float num6 = (float)Math.Max(@int.X, int2.X) + 0.5f;
			float num7 = (float)Math.Min(@int.Y, int2.Y) - 0.5f;
			float num8 = (float)Math.Max(@int.Y, int2.Y) + 0.5f;
			float num9 = (float)Math.Min(@int.Z, int2.Z) - 0.5f;
			float num10 = (float)Math.Max(@int.Z, int2.Z) + 0.5f;
			for (int num11 = 0; num11 < 2; num11++)
			{
				for (int num12 = 0; num12 < 2; num12++)
				{
					float x = ((num11 == 0) ? num5 : num6);
					float y = ((num12 == 0) ? num7 : num8);
					list.Add(new ViewSegment(new Vec3(x, y, num9), new Vec3(x, y, num10), (SegmentStyle)101));
				}
			}
			for (int num13 = 0; num13 < 2; num13++)
			{
				for (int num14 = 0; num14 < 2; num14++)
				{
					float x2 = ((num13 == 0) ? num5 : num6);
					float z = ((num14 == 0) ? num9 : num10);
					list.Add(new ViewSegment(new Vec3(x2, num7, z), new Vec3(x2, num8, z), (SegmentStyle)101));
				}
			}
			for (int num15 = 0; num15 < 2; num15++)
			{
				for (int num16 = 0; num16 < 2; num16++)
				{
					float y2 = ((num15 == 0) ? num7 : num8);
					float z2 = ((num16 == 0) ? num9 : num10);
					list.Add(new ViewSegment(new Vec3(num5, y2, z2), new Vec3(num6, y2, z2), (SegmentStyle)101));
				}
			}
		}
		int count = view.Segments.Count;
		List<ScreenSeg> list2 = new List<ScreenSeg>(count + list.Count);
		for (int num17 = 0; num17 < count + list.Count; num17++)
		{
			ViewSegment viewSegment2 = ((num17 < count) ? view.Segments[num17] : list[num17 - count]);
			if ((num17 < count && viewSegment2.Style == SegmentStyle.Guide && !hashSet.Contains(num17)) || (HideCommitted && (viewSegment2.Style == SegmentStyle.CommittedLarge || viewSegment2.Style == SegmentStyle.CommittedSmall)))
			{
				continue;
			}
			(double, double, double) tuple = vf.ToCamera(viewSegment2.A);
			(double, double, double) tuple2 = vf.ToCamera(viewSegment2.B);
			if (!(tuple.Item3 <= 0.05) || !(tuple2.Item3 <= 0.05))
			{
				if (tuple.Item3 <= 0.05)
				{
					tuple = Clip(tuple, tuple2);
				}
				else if (tuple2.Item3 <= 0.05)
				{
					tuple2 = Clip(tuple2, tuple);
				}
				Vec2 vec = Clamp(vf.Screen(tuple.Item1, tuple.Item2, tuple.Item3));
				Vec2 vec2 = Clamp(vf.Screen(tuple2.Item1, tuple2.Item2, tuple2.Item3));
				if ((!(vec.X < 0f) || !(vec2.X < 0f)) && (!(vec.X > num) || !(vec2.X > num)) && (!(vec.Y < 0f) || !(vec2.Y < 0f)) && (!(vec.Y > num2) || !(vec2.Y > num2)))
				{
					list2.Add(new ScreenSeg(vec.X, vec.Y, vec2.X, vec2.Y, viewSegment2.Style));
				}
			}
		}
		List<ScreenMark> list3 = new List<ScreenMark>(view.Markers.Count);
		List<ScreenMark> list4 = new List<ScreenMark>();
		for (int num18 = 0; num18 < view.Markers.Count; num18++)
		{
			ViewMarker viewMarker = view.Markers[num18];
			if (viewMarker.Style == MarkerStyle.Aligned && !hashSet2.Contains(num18))
			{
				continue;
			}
			Vec2? vec3 = vf.ToScreen(viewMarker.P);
			if (!vec3.HasValue)
			{
				continue;
			}
			Vec2 vec4 = Clamp(vec3.Value);
			if (!(vec4.X < -30f) && !(vec4.X > num + 30f) && !(vec4.Y < -30f) && !(vec4.Y > num2 + 30f))
			{
				ScreenMark item = new ScreenMark(vec4.X, vec4.Y, (HideCommitted && viewMarker.Style == MarkerStyle.HoverNode) ? ((MarkerStyle)15) : viewMarker.Style);
				if (viewMarker.Style == MarkerStyle.Node)
				{
					list4.Add(item);
				}
				else
				{
					list3.Add(item);
				}
			}
		}
		EnforceBudget(list2, list3, list4, num / 2f, num2 / 2f);
		return new OverlayFrame(list2.ToArray(), list3.ToArray(), hint, dynamic, vf.CamPos, vf.Forward);
		Vec2 Clamp(Vec2 p)
		{
			return new Vec2(Math.Clamp(p.X, 0f - maxX, maxX), Math.Clamp(p.Y, 0f - maxY, maxY));
		}
	}

	private static float PointSegment(Vec3 p, Vec3 a, Vec3 b)
	{
		Vec3 vec = b - a;
		float num = vec.Dot(vec);
		float num2 = ((num < 1E-06f) ? 0f : Math.Clamp((p - a).Dot(vec) / num, 0f, 1f));
		return (p - (a + vec * num2)).Length;
	}

	private static float Dist(Vec3 p, Vec3? tip)
	{
		if (tip.HasValue)
		{
			return (p - tip.Value).Length;
		}
		return 0f;
	}

	private static HashSet<int> Nearest<T>(IEnumerable<T> items, Func<T, float> dist, Func<T, int> index)
	{
		return items.OrderBy(dist).Take(3).Select(index)
			.ToHashSet();
	}

	private static int MarkerPts(MarkerStyle s)
	{
		if (s != MarkerStyle.HoverNode && s != (MarkerStyle)15)
		{
			return 4;
		}
		return 6;
	}

	private static bool Protected(MarkerStyle s)
	{
		if ((uint)(s - 1) <= 4u || s == (MarkerStyle)15)
		{
			return true;
		}
		return false;
	}

	private static void EnforceBudget(List<ScreenSeg> segs, List<ScreenMark> marks, List<ScreenMark> nodes, float cx, float cy)
	{
		nodes.Sort((ScreenMark a, ScreenMark b) => ((a.X - cx) * (a.X - cx) + (a.Y - cy) * (a.Y - cy)).CompareTo((b.X - cx) * (b.X - cx) + (b.Y - cy) * (b.Y - cy)));
		int count = nodes.Count;
		if (nodes.Count > 20)
		{
			nodes.RemoveRange(20, nodes.Count - 20);
		}
		int num = segs.Count + nodes.Count * MarkerPts(MarkerStyle.Node);
		foreach (ScreenMark mark in marks)
		{
			num += MarkerPts(mark.Style);
		}
		int num2 = num;
		int count2 = segs.Count;
		int value = marks.Count + nodes.Count;
		while (num > 300 && nodes.Count > 0)
		{
			nodes.RemoveAt(nodes.Count - 1);
			num -= MarkerPts(MarkerStyle.Node);
		}
		int num3 = marks.Count - 1;
		while (num3 >= 0 && num > 300)
		{
			if (!Protected(marks[num3].Style))
			{
				num -= MarkerPts(marks[num3].Style);
				marks.RemoveAt(num3);
			}
			num3--;
		}
		int num4 = 0;
		while (num4 < segs.Count && num > 300)
		{
			SegmentStyle style = segs[num4].Style;
			if (style == (SegmentStyle)101 || style == SegmentStyle.RubberBand || style == SegmentStyle.Blocked)
			{
				num4++;
				continue;
			}
			segs.RemoveAt(num4);
			num--;
		}
		marks.AddRange(nodes);
		if (!_capLogged && (num < num2 || count > 20))
		{
			_capLogged = true;
			Log.Write($"Overlay budget ({300} segments): before {num2} ({count2} segments, {value} markers, {count} nodes), after {num} ({segs.Count} segments, {marks.Count} markers incl. {nodes.Count} nodes); node markers limited to the {20} nearest the crosshair.");
		}
	}

	private static (double R, double U, double F) Clip((double R, double U, double F) behind, (double R, double U, double F) front)
	{
		double num = (0.1 - behind.F) / (front.F - behind.F);
		return (R: behind.R + (front.R - behind.R) * num, U: behind.U + (front.U - behind.U) * num, F: behind.F + (front.F - behind.F) * num);
	}

	public static void SubmitIfChanged(OverlayFrame frame)
	{
		if (Paused)
		{
			return;
		}
		long tickCount = Environment.TickCount64;
		OverlayFrame lastSubmitted = _lastSubmitted;
		if (lastSubmitted != null && frame.Dynamic != lastSubmitted.Dynamic && tickCount - _lastDynMs < 200)
		{
			frame = frame with
			{
				Dynamic = lastSubmitted.Dynamic
			};
		}
		if (lastSubmitted != null && Similar(lastSubmitted, frame))
		{
			SkippedUnchanged++;
			return;
		}
		if (lastSubmitted == null || frame.Dynamic != lastSubmitted.Dynamic)
		{
			_lastDynMs = tickCount;
		}
		_lastSubmitted = frame;
		_lastSubmitMs = tickCount;
		Submitted++;
		Volatile.Write(ref _latest, frame);
		Kick();
	}

	private static bool Similar(OverlayFrame a, OverlayFrame b)
	{
		if (a.Segments.Length != b.Segments.Length || a.Markers.Length != b.Markers.Length || a.Hint != b.Hint || a.Dynamic != b.Dynamic)
		{
			return false;
		}
		for (int i = 0; i < a.Segments.Length; i++)
		{
			ScreenSeg screenSeg = a.Segments[i];
			ScreenSeg screenSeg2 = b.Segments[i];
			if (screenSeg.Style != screenSeg2.Style || MathF.Abs(screenSeg.X1 - screenSeg2.X1) >= 0.5f || MathF.Abs(screenSeg.Y1 - screenSeg2.Y1) >= 0.5f || MathF.Abs(screenSeg.X2 - screenSeg2.X2) >= 0.5f || MathF.Abs(screenSeg.Y2 - screenSeg2.Y2) >= 0.5f)
			{
				return false;
			}
		}
		for (int j = 0; j < a.Markers.Length; j++)
		{
			ScreenMark screenMark = a.Markers[j];
			ScreenMark screenMark2 = b.Markers[j];
			if (screenMark.Style != screenMark2.Style || MathF.Abs(screenMark.X - screenMark2.X) >= 0.5f || MathF.Abs(screenMark.Y - screenMark2.Y) >= 0.5f)
			{
				return false;
			}
		}
		return true;
	}

	public static void Clear()
	{
		HideCommitted = false;
		Volatile.Write(ref _latest, _lastSubmitted = OverlayFrame.Empty());
		Kick();
	}

	public static void ProbeSize()
	{
		Kick();
	}

	private static void Kick()
	{
		if (Interlocked.Exchange(ref _posted, 1) == 0)
		{
			Dispatcher.UIThread.Post(Apply);
		}
	}

	private static void Apply()
	{
		Interlocked.Exchange(ref _posted, 0);
		long now = Perf.Now;
		try
		{
			OverlayFrame overlayFrame = Interlocked.Exchange(ref _latest, null);
			TopLevel topLevel = ResolveTopLevel();
			if (topLevel == null)
			{
				_lastSubmitted = null;
				return;
			}
			double width = topLevel.ClientSize.Width;
			double height = topLevel.ClientSize.Height;
			Volatile.Write(ref _w, width);
			Volatile.Write(ref _h, height);
			if (overlayFrame == null)
			{
				return;
			}
			bool flag = overlayFrame.Segments.Length != 0 || overlayFrame.Markers.Length != 0 || overlayFrame.Hint.Length > 0 || overlayFrame.Dynamic.Length > 0;
			if (!flag && _root == null)
			{
				return;
			}
			if (!EnsureUi(topLevel))
			{
				_lastSubmitted = null;
				return;
			}
			if (flag != _rootVisible)
			{
				_rootVisible = flag;
				_root.IsVisible = flag;
			}
			if (flag)
			{
				if (width != _canvasW || height != _canvasH)
				{
					_canvasW = width;
					_canvasH = height;
					_root.Width = width;
					_root.Height = height;
					_canvas.Width = width;
					_canvas.Height = height;
				}
				Draw(overlayFrame);
				if (!_firstDraw)
				{
					_firstDraw = true;
					Log.Write($"Overlay: first frame drawn ({overlayFrame.Segments.Length} segments, {overlayFrame.Markers.Length} markers, window {width:0}x{height:0}).");
				}
			}
		}
		catch (Exception value)
		{
			Tool.Once("overlay-fail", $"Overlay draw failed: {value}");
		}
		finally
		{
			Perf.UiApply(now);
		}
	}

	private static bool EnsureUi(TopLevel top)
	{
		if (_root != null && _root.GetVisualRoot() != null)
		{
			return true;
		}
		OverlayLayer overlayLayer = OverlayLayer.GetOverlayLayer(top);
		if (overlayLayer == null)
		{
			return false;
		}
		if (_root != null)
		{
			(_root.Parent as Panel)?.Children.Remove(_root);
		}
		_canvas = new Canvas
		{
			IsHitTestVisible = false
		};
		_hint = new TextBlock
		{
			Foreground = new SolidColorBrush(Colors.White),
			FontSize = 16.0,
			TextAlignment = TextAlignment.Center,
			IsHitTestVisible = false,
			IsVisible = false
		};
		_dynamic = new TextBlock
		{
			Foreground = new SolidColorBrush(Colors.White),
			FontSize = 18.0,
			TextAlignment = TextAlignment.Center,
			IsHitTestVisible = false,
			IsVisible = false
		};
		_shownHint = (_shownDynamic = "");
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Vertical,
			IsHitTestVisible = false
		};
		stackPanel.Children.Add(_hint);
		stackPanel.Children.Add(_dynamic);
		_statusBox = new Border
		{
			Background = new SolidColorBrush(Color.FromRgb(0, 0, 0), 0.55),
			CornerRadius = new CornerRadius(4.0),
			Padding = new Thickness(12.0, 5.0),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Bottom,
			Margin = new Thickness(0.0, 0.0, 0.0, 150.0),
			IsHitTestVisible = false,
			IsVisible = false,
			Child = stackPanel
		};
		_root = new Grid
		{
			IsHitTestVisible = false,
			IsVisible = false
		};
		_rootVisible = false;
		_canvasW = (_canvasH = -1.0);
		_root.Children.Add(_canvas);
		_root.Children.Add(_statusBox);
		_linePaths.Clear();
		foreach (IGrouping<(Color, double, double), SegmentStyle> item6 in AllSegmentStyles.GroupBy(Look))
		{
			(Color, double, double) key = item6.Key;
			Color item = key.Item1;
			double item2 = key.Item2;
			double item3 = key.Item3;
			PathSlot[] array = new PathSlot[2];
			for (int i = 0; i < 2; i++)
			{
				Path path = new Path
				{
					Stroke = new SolidColorBrush(item, item2),
					StrokeThickness = item3,
					StrokeLineCap = PenLineCap.Round,
					StrokeJoin = PenLineJoin.Round,
					IsHitTestVisible = false,
					IsVisible = false
				};
				array[i] = new PathSlot
				{
					Path = path
				};
				_canvas.Children.Add(path);
			}
			_linePaths.Add(new LinePath
			{
				Slots = array,
				Styles = item6.ToArray()
			});
		}
		MarkerStyle[] allMarkerStyles = AllMarkerStyles;
		foreach (MarkerStyle markerStyle in allMarkerStyles)
		{
			(double Size, Color Colour, bool Filled) tuple = MarkerLook(markerStyle);
			Color item4 = tuple.Colour;
			bool item5 = tuple.Filled;
			SolidColorBrush solidColorBrush = new SolidColorBrush(item4);
			PathSlot[] array2 = new PathSlot[2];
			for (int k = 0; k < 2; k++)
			{
				Path path2 = new Path
				{
					Stroke = solidColorBrush,
					StrokeThickness = (item5 ? 1.5 : 2.5),
					Fill = (item5 ? solidColorBrush : null),
					IsHitTestVisible = false,
					IsVisible = false
				};
				array2[k] = new PathSlot
				{
					Path = path2
				};
				_canvas.Children.Add(path2);
			}
			_markerPaths[(int)markerStyle] = array2;
		}
		overlayLayer.Children.Add(_root);
		Log.Write($"Overlay: layer attached ({_linePaths.Count} line paths, {AllMarkerStyles.Length} marker paths, x{2} chunk slots each, fixed).");
		return true;
	}

	private static void Draw(OverlayFrame f)
	{
		foreach (LinePath linePath in _linePaths)
		{
			_segTmp.Clear();
			ScreenSeg[] segments = f.Segments;
			for (int i = 0; i < segments.Length; i++)
			{
				ScreenSeg item = segments[i];
				if (Array.IndexOf(linePath.Styles, item.Style) >= 0)
				{
					_segTmp.Add(item);
				}
			}
			for (int j = 0; j < 2; j++)
			{
				PathSlot pathSlot = linePath.Slots[j];
				int num = j * 150;
				int num2 = Math.Min(150, _segTmp.Count - num);
				if (num2 <= 0)
				{
					Hide(pathSlot);
					continue;
				}
				HashCode hashCode = default;
				for (int k = num; k < num + num2; k++)
				{
					ScreenSeg screenSeg = _segTmp[k];
					hashCode.Add((int)MathF.Round(screenSeg.X1 * 2f));
					hashCode.Add((int)MathF.Round(screenSeg.Y1 * 2f));
					hashCode.Add((int)MathF.Round(screenSeg.X2 * 2f));
					hashCode.Add((int)MathF.Round(screenSeg.Y2 * 2f));
					hashCode.Add((int)screenSeg.Style);
				}
				int num3 = hashCode.ToHashCode();
				if (pathSlot.Visible && num3 == pathSlot.Hash)
				{
					continue;
				}
				StreamGeometry streamGeometry = new StreamGeometry();
				using (StreamGeometryContext streamGeometryContext = streamGeometry.Open())
				{
					for (int l = num; l < num + num2; l++)
					{
						ScreenSeg screenSeg2 = _segTmp[l];
						streamGeometryContext.BeginFigure(new Point(screenSeg2.X1, screenSeg2.Y1), isFilled: false);
						streamGeometryContext.LineTo(new Point(screenSeg2.X2, screenSeg2.Y2));
						streamGeometryContext.EndFigure(isClosed: false);
					}
				}
				Assign(pathSlot, streamGeometry, num3);
			}
		}
		MarkerStyle[] allMarkerStyles = AllMarkerStyles;
		foreach (MarkerStyle markerStyle in allMarkerStyles)
		{
			PathSlot[] array = _markerPaths[(int)markerStyle];
			_markTmp.Clear();
			ScreenMark[] markers = f.Markers;
			for (int m = 0; m < markers.Length; m++)
			{
				ScreenMark item2 = markers[m];
				if (item2.Style == markerStyle)
				{
					_markTmp.Add(item2);
				}
			}
			int num4 = MarkerPts(markerStyle);
			int num5 = 150 / num4;
			(double Size, Color Colour, bool Filled) tuple = MarkerLook(markerStyle);
			double item3 = tuple.Size;
			bool item4 = tuple.Filled;
			float num6 = (float)item3 / 2f;
			for (int n = 0; n < 2; n++)
			{
				PathSlot pathSlot2 = array[n];
				int num7 = n * num5;
				int num8 = Math.Min(num5, _markTmp.Count - num7);
				if (num8 <= 0)
				{
					Hide(pathSlot2);
					continue;
				}
				HashCode hashCode2 = default;
				for (int num9 = num7; num9 < num7 + num8; num9++)
				{
					hashCode2.Add((int)MathF.Round(_markTmp[num9].X * 2f));
					hashCode2.Add((int)MathF.Round(_markTmp[num9].Y * 2f));
				}
				int num10 = hashCode2.ToHashCode();
				if (pathSlot2.Visible && num10 == pathSlot2.Hash)
				{
					continue;
				}
				StreamGeometry streamGeometry2 = new StreamGeometry();
				using (StreamGeometryContext streamGeometryContext2 = streamGeometry2.Open())
				{
					for (int num11 = num7; num11 < num7 + num8; num11++)
					{
						ScreenMark screenMark = _markTmp[num11];
						streamGeometryContext2.BeginFigure(new Point(screenMark.X + num6, screenMark.Y), item4);
						for (int num12 = 1; num12 < num4; num12++)
						{
							double num13 = (double)num12 * (Math.PI * 2.0 / (double)num4);
							streamGeometryContext2.LineTo(new Point((double)screenMark.X + (double)num6 * Math.Cos(num13), (double)screenMark.Y + (double)num6 * Math.Sin(num13)));
						}
						streamGeometryContext2.EndFigure(isClosed: true);
					}
				}
				Assign(pathSlot2, streamGeometry2, num10);
			}
		}
		if (!string.Equals(f.Hint, _shownHint, StringComparison.Ordinal))
		{
			_shownHint = f.Hint;
			_hint.Text = f.Hint;
			_hint.IsVisible = f.Hint.Length > 0;
		}
		if (!string.Equals(f.Dynamic, _shownDynamic, StringComparison.Ordinal))
		{
			_shownDynamic = f.Dynamic;
			_dynamic.Text = f.Dynamic;
			_dynamic.IsVisible = f.Dynamic.Length > 0;
		}
		bool flag = f.Hint.Length > 0 || f.Dynamic.Length > 0;
		if (_statusBox.IsVisible != flag)
		{
			_statusBox.IsVisible = flag;
		}
	}

	private static void Hide(PathSlot slot)
	{
		if (slot.Visible)
		{
			slot.Visible = false;
			slot.Hash = 0;
			slot.Path.IsVisible = false;
		}
	}

	private static void Assign(PathSlot slot, StreamGeometry geo, int hash)
	{
		StreamGeometry? geo2 = slot.Geo;
		slot.Path.Data = geo;
		slot.Geo = geo;
		slot.Hash = hash;
		if (!slot.Visible)
		{
			slot.Visible = true;
			slot.Path.IsVisible = true;
		}
		if (geo2 is IDisposable disposable)
		{
			try
			{
				disposable.Dispose();
			}
			catch
			{
			}
		}
	}

	private static (Color Colour, double Opacity, double Thickness) Look(SegmentStyle s)
	{
		return s switch
		{
			SegmentStyle.CommittedLarge => (Colour: Color.FromRgb(63, 169, 245), Opacity: 0.95, Thickness: 7.0), 
			SegmentStyle.CommittedSmall => (Colour: Color.FromRgb(byte.MaxValue, 179, 43), Opacity: 0.95, Thickness: 4.0), 
			SegmentStyle.Blocked => (Colour: Color.FromRgb(byte.MaxValue, 64, 64), Opacity: 0.95, Thickness: 5.0), 
			SegmentStyle.RubberBand => (Colour: Colors.White, Opacity: 0.9, Thickness: 3.0), 
			SegmentStyle.AutoJoin => (Colour: Color.FromRgb(76, 209, 55), Opacity: 0.95, Thickness: 4.0), 
			SegmentStyle.Guide => (Colour: Color.FromRgb(180, 140, byte.MaxValue), Opacity: 0.6, Thickness: 1.5), 
			(SegmentStyle)100 => (Colour: Color.FromRgb(128, 240, byte.MaxValue), Opacity: 0.4, Thickness: 1.5), 
			(SegmentStyle)101 => (Colour: Color.FromRgb(0, 229, byte.MaxValue), Opacity: 1.0, Thickness: 2.5), 
			_ => (Colour: Colors.White, Opacity: 0.9, Thickness: 3.0), 
		};
	}

	private static (double Size, Color Colour, bool Filled) MarkerLook(MarkerStyle s)
	{
		(int, Color, bool) tuple = s switch
		{
			MarkerStyle.Node => (9, Color.FromRgb(230, 230, 230), false), 
			MarkerStyle.HoverNode => (22, Color.FromRgb(0, 229, byte.MaxValue), false), 
			MarkerStyle.StartPort => (14, Color.FromRgb(76, 209, 55), true), 
			MarkerStyle.TargetPort => (14, Color.FromRgb(76, 209, 55), true), 
			MarkerStyle.Invalid => (14, Color.FromRgb(byte.MaxValue, 64, 64), true), 
			(MarkerStyle)15 => (30, Color.FromRgb(154, byte.MaxValue, byte.MaxValue), false), 
			MarkerStyle.Tip => (10, Colors.White, true), 
			MarkerStyle.Aligned => (16, Color.FromRgb(180, 140, byte.MaxValue), false), 
			_ => (9, Colors.White, false), 
		};
		return (Size: tuple.Item1, Colour: tuple.Item2, Filled: tuple.Item3);
	}

	private static TopLevel? ResolveTopLevel()
	{
		Application current = Application.Current;
		if (current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: not null } classicDesktopStyleApplicationLifetime)
		{
			return classicDesktopStyleApplicationLifetime.MainWindow;
		}
		if (current?.ApplicationLifetime is ISingleViewApplicationLifetime { MainView: not null } singleViewApplicationLifetime)
		{
			return TopLevel.GetTopLevel(singleViewApplicationLifetime.MainView);
		}
		return null;
	}
}

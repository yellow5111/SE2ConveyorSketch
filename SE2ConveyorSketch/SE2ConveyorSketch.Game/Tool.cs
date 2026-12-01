using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using SE2ConveyorSketch.Sketch;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class Tool
{
	public static volatile bool Active;

	public static volatile bool Stopped;

	private static readonly HashSet<string> OnceKeys = new HashSet<string>();

	private static PieceCatalog? _catalog;

	private static Session? _session;

	private static SketchController? _ctrl;

	private static CubeGridComponent? _sketchGrid;

	private static CubeGridComponent? _frameGrid;

	private static readonly SketchSettings Settings = new SketchSettings
	{
		SnapCells = 1
	};

	private static string _flash = "";

	private static long _flashUntil;

	private static long _faultUntil;

	private static int _loopFlag;

	private static bool _fresh;

	private static bool _exitHooked;

	private static long _occCalls;

	private static long _occMisses;

	private static long _occTicks;

	private static long _terrCalls;

	private static long _terrTicks;

	private static long _slowLogAt;

	private static bool _lastStarted;

	private static bool _lastAimedPort;

	private static int _lastSegments = -1;

	private static readonly Dictionary<Int3, bool> _occ = new Dictionary<Int3, bool>();

	private static CubeGridComponent? _occGrid;

	private static long _occUntil;

	private static readonly Stopwatch _frameWatch = new Stopwatch();

	private static double _frameMaxMs;

	private static double _frameSumMs;

	private static int _frameCount;

	private static long _frameLogAt;

	private const int MaxAligned = 3;

	private static long NowMs => Environment.TickCount64;

	private static bool HasWork
	{
		get
		{
			if (!Active && !Placer.Busy)
			{
				return !SketchInput.Commands.IsEmpty;
			}
			return true;
		}
	}

	public static void Once(string key, string message)
	{
		lock (OnceKeys)
		{
			if (!OnceKeys.Add(key))
			{
				return;
			}
		}
		Log.Write(message);
	}

	public static void EnsureStarted()
	{
		SketchInput.EnsureSubscribed();
		if (Stopped)
		{
			return;
		}
		if (!_exitHooked)
		{
			_exitHooked = true;
			try
			{
				Singleton<VRageCore>.Instance.OnApplicationExiting += OnExiting;
			}
			catch (Exception ex)
			{
				Log.Write("No exit event to hook (" + ex.Message + ").");
			}
		}
		if (Active || Placer.Busy || !SketchInput.Commands.IsEmpty)
		{
			WakeLoop();
		}
	}

	private static void OnExiting()
	{
		Stopped = true;
		Active = false;
		SketchInput.Modal = false;
		Placer.Cancel();
		try
		{
			Ghosts.Clear("game exiting");
		}
		catch
		{
		}
		Log.Write("Game exiting: frame loop stopped.");
	}

	public static void WakeLoop()
	{
		if (Stopped || Interlocked.CompareExchange(ref _loopFlag, 1, 0) != 0)
		{
			return;
		}
		_fresh = true;
		try
		{
			Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(Frame);
			Log.Write("Frame loop started.");
		}
		catch (Exception ex)
		{
			Interlocked.Exchange(ref _loopFlag, 0);
			Once("wake-fail", "Frame loop could not start: " + ex.Message);
		}
	}

	public static void Stop()
	{
		bool stopped = Stopped;
		Stopped = true;
		Active = false;
		SketchInput.Modal = false;
		Placer.Cancel();
		try
		{
			Overlay.Clear();
		}
		catch
		{
		}
		if (stopped)
		{
			return;
		}
		try
		{
			Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() =>
			{
				try
				{
					Highlights.ClearAll();
				}
				catch
				{
				}
				try
				{
					Ghosts.Clear("plugin stopped");
				}
				catch
				{
				}
				GridPorts.Reset();
			});
		}
		catch
		{
		}
	}

	private static void ForceOff(string why)
	{
		bool active = Active;
		Active = false;
		SketchInput.Modal = false;
		_ctrl = null;
		_sketchGrid = null;
		_frameGrid = null;
		_session = null;
		Placer.Cancel();
		try
		{
			Highlights.ClearAll();
		}
		catch
		{
		}
		try
		{
			Ghosts.Clear("tool forced off");
		}
		catch
		{
		}
		GridPorts.Reset();
		Overlay.Paused = false;
		try
		{
			Overlay.Clear();
		}
		catch
		{
		}
		if (active)
		{
			Log.Write("Tool OFF (" + why + ").");
		}
	}

	private static void Frame()
	{
		if (Stopped)
		{
			Interlocked.Exchange(ref _loopFlag, 0);
			return;
		}
		if (_fresh)
		{
			_fresh = false;
			Perf.Restart();
			ResetFrameTiming();
		}
		Perf.Frame(Active, Overlay.Paused);
		try
		{
			Feature sketch = Hooks.Sketch;
			if (sketch == null || !sketch.On)
			{
				if (Active || SketchInput.Modal)
				{
					ForceOff("Sketch tool feature is off");
				}
				else
				{
					Ghosts.Clear("sketch feature off");
				}
				Cmd result;
				while (SketchInput.Commands.TryDequeue(out result))
				{
				}
			}
			else
			{
				Hooks.Sketch.Run(FrameCore);
			}
		}
		catch (Exception value)
		{
			Once("frame-fail", $"Frame failed: {value}");
		}
		if (!Stopped && HasWork)
		{
			try
			{
				Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(Frame, TimeSpan.FromMilliseconds(15L, 0L));
				return;
			}
			catch (Exception ex)
			{
				Once("resched-fail", "Frame loop could not reschedule: " + ex.Message);
			}
		}
		Perf.Frame(Active, Overlay.Paused, sample: false);
		Interlocked.Exchange(ref _loopFlag, 0);
		Log.Write("Frame loop stopped (idle).");
		if (!Stopped && HasWork)
		{
			WakeLoop();
		}
	}

	private static void FrameCore()
	{
		if (Placer.Busy && !Active)
		{
			try
			{
				Sessions.Refresh();
			}
			catch
			{
			}
			if (Sessions.Client == null)
			{
				Log.Write("Build: client session gone - cancelling the build.");
				Placer.Cancel();
			}
		}
		if (Hooks.Build.On && Placer.Busy)
		{
			Placer.Step();
		}
		Cmd result;
		while (SketchInput.Commands.TryDequeue(out result))
		{
			try
			{
				Handle(result);
			}
			catch (Exception value)
			{
				Once("cmd-fail-" + result, $"Command {result} failed: {value}");
			}
		}
		if (!Active)
		{
			return;
		}
		try
		{
			Sessions.Refresh();
		}
		catch
		{
		}
		Session client = Sessions.Client;
		if (client == null || client != _session)
		{
			SetActive(on: false, (client == null) ? "no client session" : "client session changed");
			return;
		}
		try
		{
			TimeFrame(() =>
			{
				AimFrame(client);
			});
		}
		catch (Exception value2)
		{
			Log.Write($"Aim/overlay frame failed, tool turned off: {value2}");
			SetActive(on: false, "aim frame error");
		}
	}

	private static void Handle(Cmd cmd)
	{
		if (cmd == Cmd.Toggle)
		{
			SetActive(!Active, "toggle key");
		}
		else
		{
			if (!Active)
			{
				return;
			}
			switch (cmd)
			{
			case Cmd.Click:
				DoClick();
				break;
			case Cmd.Undo:
				DoUndo();
				break;
			case Cmd.Build:
				DoBuild();
				break;
			case Cmd.PauseOverlay:
				Overlay.Paused = !Overlay.Paused;
				Log.Write(Overlay.Paused ? "Overlay drawing paused" : "Overlay drawing resumed");
				if (Overlay.Paused)
				{
					Overlay.Clear();
				}
				Flash(Overlay.Paused ? "Overlay drawing paused (Numpad8)" : "Overlay drawing resumed");
				break;
			case Cmd.GhostToggle:
				Flash(Ghosts.Toggle() ? "Ghost preview on (Numpad9)" : "Ghost preview off (Numpad9)");
				break;
			case Cmd.Escape:
				if (_ctrl != null && Guard("HasStarted", () => _ctrl.HasStarted, fallback: false))
				{
					Log.Write("Sketch cancelled (Escape).");
					NewController();
					Flash("Sketch cancelled");
				}
				else
				{
					SetActive(on: false, "Escape with no sketch");
				}
				break;
			}
		}
	}

	private static void SetActive(bool on, string why)
	{
		if (on == Active)
		{
			return;
		}
		if (on)
		{
			Session client = Sessions.Client;
			if (client == null)
			{
				Log.Write("Tool: cannot turn on - no client session.");
			}
			else if (Hooks.Sketch.On)
			{
				_catalog = Catalog.Build(client);
				if (_catalog == null)
				{
					Log.Write("Tool: cannot turn on - the piece catalog could not be built from the game definitions.");
					return;
				}
				NewController();
				_session = client;
				Active = true;
				Overlay.ProbeSize();
				Log.Write("Tool ON (" + why + "). LMB click, RMB build, Backspace undo, Escape cancel/off.");
			}
			return;
		}
		Active = false;
		SketchInput.Modal = false;
		_ctrl = null;
		_sketchGrid = null;
		_frameGrid = null;
		_session = null;
		Placer.Cancel();
		try
		{
			Highlights.ClearAll();
		}
		catch
		{
		}
		Ghosts.Clear("tool off");
		GridPorts.Reset();
		Overlay.Paused = false;
		if (Hooks.Overlay.On)
		{
			Overlay.Clear();
		}
		Log.Write("Tool OFF (" + why + ").");
	}

	private static void NewController()
	{
		_sketchGrid = null;
		_faultUntil = 0L;
		Ghosts.Clear("sketch reset");
		try
		{
			Highlights.ClearAll();
		}
		catch
		{
		}
		GridPorts.Reset();
		_ctrl = Guard("new SketchController", () => new SketchController(_catalog, Settings, IsOccupied), null);
	}

	private static bool IsOccupied(Int3 c)
	{
		CubeGridComponent cubeGridComponent = _sketchGrid ?? _frameGrid;
		if (cubeGridComponent == null)
		{
			return false;
		}
		if (cubeGridComponent != _occGrid || NowMs > _occUntil)
		{
			_occ.Clear();
			_occGrid = cubeGridComponent;
			_occUntil = NowMs + 2000;
		}
		_occCalls++;
		if (!_occ.TryGetValue(c, out var value))
		{
			long now = Perf.Now;
			value = (_occ[c] = cubeGridComponent.GetBlock(new Vector3I(c.X, c.Y, c.Z)) != null);
			_occMisses++;
			_occTicks += Perf.Now - now;
		}
		return value;
	}

	private static void ResetFrameTiming()
	{
		_frameSumMs = (_frameMaxMs = 0.0);
		_frameCount = 0;
		_frameLogAt = NowMs + 5000;
	}

	private static void TimeFrame(Action body)
	{
		_frameWatch.Restart();
		body();
		double totalMilliseconds = _frameWatch.Elapsed.TotalMilliseconds;
		_frameSumMs += totalMilliseconds;
		_frameCount++;
		if (totalMilliseconds > _frameMaxMs)
		{
			_frameMaxMs = totalMilliseconds;
		}
		if (NowMs >= _frameLogAt)
		{
			if (_frameCount > 0)
			{
				Log.Write($"Frame timing: {_frameCount} frames, avg {_frameSumMs / (double)_frameCount:0.00} ms, max {_frameMaxMs:0.00} ms");
			}
			_frameLogAt = NowMs + 5000;
			_frameSumMs = (_frameMaxMs = 0.0);
			_frameCount = 0;
		}
	}

	private static void DoClick()
	{
		if (_ctrl != null && NowMs >= _faultUntil)
		{
			ClickOutcome clickOutcome = Guard("Click", () => _ctrl.Click(), ClickOutcome.Ignored);
			bool flag = Guard("HasStarted", () => _ctrl.HasStarted, fallback: false);
			if (flag && _sketchGrid == null)
			{
				_sketchGrid = _frameGrid;
			}
			Log.Write($"Click: {clickOutcome}{(flag ? (" (sketch grid " + ((_sketchGrid != null) ? "locked" : "unknown") + ")") : "")}");
			if (clickOutcome == ClickOutcome.Rejected)
			{
				Flash("Can't go there");
			}
		}
	}

	private static void DoUndo()
	{
		if (_ctrl != null && NowMs >= _faultUntil)
		{
			bool flag = Guard("Undo", () => _ctrl.Undo(), fallback: false);
			if (!Guard("HasStarted", () => _ctrl.HasStarted, fallback: false))
			{
				_sketchGrid = null;
			}
			Log.Write("Undo: " + (flag ? "done" : "nothing to undo"));
		}
	}

	private static void DoBuild()
	{
		if (_ctrl == null || NowMs < _faultUntil)
		{
			return;
		}
		if (!Guard("HasStarted", () => _ctrl.HasStarted, fallback: false))
		{
			Flash("Nothing to build - click a conveyor port first");
			return;
		}
		if (!Hooks.Build.On)
		{
			Flash("Building is unavailable on this game build");
			Log.Write("Build refused: feature off (" + Hooks.Build.OffReason + ").");
			return;
		}
		CubeGridComponent cubeGridComponent = _sketchGrid ?? _frameGrid;
		if (cubeGridComponent == null)
		{
			Flash("No grid to build on");
			return;
		}
		Log.Write("Build: fitting the route.");
		FitResult fitResult = Guard("Fit", () => _ctrl.Fit(), null);
		if (fitResult == null)
		{
			return;
		}
		foreach (string problem in fitResult.Problems)
		{
			Log.Write("Build problem: " + problem);
		}
		if (!fitResult.Ok)
		{
			Flash((fitResult.Problems.Count > 0) ? ("Can't build: " + fitResult.Problems[0]) : "Can't build: nothing to place");
			return;
		}
		Log.Write($"Build: fit OK - {fitResult.Pieces.Count} pieces.");
		Placer.Enqueue(cubeGridComponent, fitResult.Pieces.ToList());
		WakeLoop();
		Flash($"Building {fitResult.Pieces.Count} pieces...");
		NewController();
	}

	private static void AimFrame(Session client)
	{
		if (!SketchInput.Focused)
		{
			Highlights.ClearAll();
			if (Hooks.Overlay.On)
			{
				Overlay.SubmitIfChanged(OverlayFrame.Empty());
			}
			return;
		}
		AimResult aim = Aim.Compute(client, _sketchGrid, _frameGrid, Overlay.Width, Overlay.Height, out var sketchGridGone);
		if (sketchGridGone)
		{
			Log.Write("Sketch grid is gone - sketch cancelled.");
			NewController();
			Flash("Grid gone - sketch cancelled");
			return;
		}
		string controllerStatus;
		if (_ctrl == null)
		{
			Highlights.ClearAll();
			controllerStatus = "Route logic unavailable (see log)";
		}
		else if (aim == null)
		{
			Highlights.ClearAll();
			controllerStatus = "Aim at a free conveyor port to start";
		}
		else
		{
			_frameGrid = aim.Grid;
			if (NowMs < _faultUntil)
			{
				Highlights.ClearAll();
				controllerStatus = "Route logic error (see log)";
			}
			else
			{
				aim.Input.NewRouteModifier = SketchInput.Shift;
				if (_sketchGrid != null)
				{
					aim.Input.GridFreePorts = GridPorts.Get(_sketchGrid);
					Func<Vec3, Vec3, float, float> func = Terrain.Make(client, in aim.View);
					if (func != null)
					{
						Func<Vec3, Vec3, float, float> inner = func;
						func = (Vec3 a, Vec3 b, float c) =>
						{
							long now = Perf.Now;
							try
							{
								return inner(a, b, c);
							}
							finally
							{
								_terrCalls++;
								_terrTicks += Perf.Now - now;
							}
						};
					}
					aim.Input.TerrainFreeLength = func;
				}
				_lastAimedPort = aim.Input.AimedFreePort != null;
				SketchView sketchView = (Guard("UpdateAim", () =>
				{
					_ctrl.UpdateAim(aim.Input);
					return true;
				}, fallback: false) ? Guard("View", () => _ctrl.View, null) : null);
				if (sketchView != null)
				{
					_lastSegments = sketchView.Segments.Count;
					Highlights.Sync(aim.Grid, NearestAligned(sketchView));
					Feature ghosts = Hooks.Ghosts;
					if (ghosts != null && ghosts.On)
					{
						Ghosts.Sync(_ctrl, _sketchGrid);
						Ghosts.Select(sketchView.HoverPieceIndex);
					}
					else
					{
						Ghosts.Clear("ghost feature off");
					}
					Feature ghosts2 = Hooks.Ghosts;
					Overlay.HideCommitted = ghosts2 != null && ghosts2.On && Ghosts.Showing;
					if (Hooks.Overlay.On && !Overlay.Paused)
					{
						var (hint, dynamic) = Texts(sketchView.Status);
						Overlay.SubmitIfChanged(Overlay.Build(sketchView, in aim.View, hint, dynamic, HoverPiece(sketchView.HoverPieceIndex)));
					}
					return;
				}
				Highlights.ClearAll();
				controllerStatus = "Route logic error (see log)";
			}
		}
		if (Hooks.Overlay.On)
		{
			Overlay.SubmitIfChanged(OverlayFrame.Empty(Status(controllerStatus)));
		}
	}

	private static PlannedPiece? HoverPiece(int index)
	{
		if (index < 0 || _ctrl == null)
		{
			return null;
		}
		IReadOnlyList<PlannedPiece> readOnlyList = Guard("PreviewPieces", () => _ctrl.PreviewPieces, null);
		if (readOnlyList == null || index >= readOnlyList.Count)
		{
			return null;
		}
		return readOnlyList[index];
	}

	private static List<PortRef> NearestAligned(SketchView view)
	{
		if (view.AlignedPorts.Count <= 3)
		{
			return view.AlignedPorts;
		}
		Vec3? vec = null;
		foreach (ViewMarker marker in view.Markers)
		{
			if (marker.Style == MarkerStyle.Tip)
			{
				vec = marker.P;
				break;
			}
		}
		if (!vec.HasValue)
		{
			return view.AlignedPorts.Take(3).ToList();
		}
		Vec3 t = vec.Value;
		return view.AlignedPorts.OrderBy((PortRef p) => (p.Centre - t).Length).Take(3).ToList();
	}

	private static (string Hint, string Dynamic) Texts(string controllerStatus)
	{
		bool flag = NowMs < _flashUntil;
		string text = (Highlights.Any ? ("aligned with " + Highlights.Names()) : "");
		if (_ctrl != null && Guard("HasStarted", () => _ctrl.HasStarted, fallback: false))
		{
			string text2 = ((controllerStatus.Length > 0 && text.Length > 0) ? (controllerStatus + "  |  " + text) : (controllerStatus + text));
			return (Hint: "Backspace/Ctrl+Z = undo", Dynamic: flag ? _flash : text2);
		}
		return (Hint: flag ? _flash : controllerStatus, Dynamic: text);
	}

	private static string Status(string controllerStatus)
	{
		if (NowMs >= _flashUntil)
		{
			return controllerStatus;
		}
		return _flash;
	}

	private static void Flash(string text)
	{
		_flash = text;
		_flashUntil = NowMs + 3500;
	}

	private static T Guard<T>(string what, Func<T> call, T fallback)
	{
		long occCalls = _occCalls;
		long occMisses = _occMisses;
		long occTicks = _occTicks;
		long terrCalls = _terrCalls;
		long terrTicks = _terrTicks;
		long now = Perf.Now;
		try
		{
			T val = call();
			if (what == "HasStarted" && val is bool lastStarted)
			{
				_lastStarted = lastStarted;
			}
			return val;
		}
		catch (Exception ex)
		{
			Once("ctrl-" + what, "Route logic failed in " + what + ": " + ((ex is NotImplementedException) ? "NotImplemented" : ex.ToString()));
			_faultUntil = NowMs + 2000;
			return fallback;
		}
		finally
		{
			double num = (double)(Perf.Now - now) * 1000.0 / (double)Stopwatch.Frequency;
			if (num > 20.0 && NowMs >= _slowLogAt)
			{
				_slowLogAt = NowMs + 1000;
				Log.Write($"SLOW controller call {what}: {num:0.0} ms | isOccupied {_occCalls - occCalls} calls ({_occMisses - occMisses} real lookups, {F(_occTicks - occTicks):0.0} ms) | terrain {_terrCalls - terrCalls} calls, {F(_terrTicks - terrTicks):0.0} ms | started={_lastStarted} segments={((_lastSegments >= 0) ? _lastSegments.ToString() : "?")} | aimedPort={(_lastAimedPort ? "set" : "none")}");
			}
		}
		static double F(long ticks)
		{
			return (double)ticks * 1000.0 / (double)Stopwatch.Frequency;
		}
	}
}

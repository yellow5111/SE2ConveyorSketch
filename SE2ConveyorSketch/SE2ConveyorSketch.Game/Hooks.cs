using System;
using Keen.Game2.Client.GameSystems.BlockPlacement.BlockPlacer;
using Keen.Game2.Client.GameSystems.Render;
using Keen.Game2.Simulation.GameSystems.BlockPlacement.Projections;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Input;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace SE2ConveyorSketch.Game;

[FeatureDeclarations]
internal static class Hooks
{
	public static Feature Sketch;

	public static Feature Overlay;

	public static Feature Build;

	public static Feature Swallow;

	public static Feature Ghosts;

	public static void Declare()
	{
		Sketch = Feature.Define("Sketch tool", (Feature f) =>
		{
			f.NeedMethod(typeof(CubeGridComponent), "GetBlock", new Type[1] { typeof(Vector3I) });
		});
		Overlay = Feature.Define("Route overlay", (Feature f) =>
		{
		}, Sketch);
		Build = Feature.Define("Build route", Placer.Declare, Sketch);
		Ghosts = Feature.Define("Ghost preview", (Feature f) =>
		{
			f.NeedProperty(typeof(BlockPlacerEntityComponentDefinition), "PreviewerPrefab");
			f.NeedProperty(typeof(ProjectionSourceComponent), "ProjectionData");
			f.NeedMethod(typeof(PreviewHostComponent), "Show");
			f.NeedMethod(typeof(IEntitySpawner), "SpawnEntity");
			f.NeedMethod(typeof(IEntitySpawner), "DeleteEntity");
		}, Sketch);
		Swallow = Feature.Define("Swallow tool clicks", (Feature f) =>
		{
			f.Prefix(typeof(InputContext), "Dispatch", typeof(Hooks), "DispatchPrefix");
		}, Sketch);
	}

	public static void Tick()
	{
		Sketch.Run(Tool.EnsureStarted);
	}

	public static void Shutdown()
	{
		Tool.Stop();
	}

	private static bool DispatchPrefix(InputActionDefinition action, ControlActivation activation)
	{
		long now = Perf.Now;
		try
		{
			return DispatchCore(action, activation);
		}
		finally
		{
			Perf.Dispatch(now);
		}
	}

	private static bool DispatchCore(InputActionDefinition action, ControlActivation activation)
	{
		if (SketchInput.Modal && Tool.Active)
		{
			Feature sketch = Sketch;
			if (sketch != null && sketch.On && activation != ControlActivation.End && activation != ControlActivation.Cancel)
			{
				try
				{
					if (SketchInput.IsSwallowed(action.Guid))
					{
						Tool.Once("swallow", "First tool/Escape action swallowed while the sketch tool is on.");
						return false;
					}
				}
				catch
				{
				}
				return true;
			}
		}
		return true;
	}
}

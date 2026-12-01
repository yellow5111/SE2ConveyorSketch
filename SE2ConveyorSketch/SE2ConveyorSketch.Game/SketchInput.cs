using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Keen.VRage.Core;
using Keen.VRage.Core.Input;
using Keen.VRage.Core.Platform;
using Keen.VRage.DCS.Components;
using Keen.VRage.Input;
using Keen.VRage.Input.EngineComponents;
using Keen.VRage.Library.Utils;
using SE2Core;
using SE2PluginHub.Shared;

namespace SE2ConveyorSketch.Game;

internal static class SketchInput
{
	private static readonly HashSet<Guid> Swallowed = new HashSet<Guid>
	{
		new Guid("7dff0428-9066-423e-abb6-0561ffe02ce1"),
		new Guid("f1789abd-986b-464a-9c2a-7ebd13c53c25"),
		new Guid("ba689cc1-83f3-4473-aef6-882607dd3467")
	};

	private static readonly DigitalInput ToggleKey = HubKeys.Get("toggle", "Keyboard::Numpad7");

	public static readonly ConcurrentQueue<Cmd> Commands = new ConcurrentQueue<Cmd>();

	public static volatile bool Modal;

	public static volatile bool Focused = true;

	public static volatile bool Shift;

	private static bool _subscribed;

	private static bool _toggleWas;

	private static bool _activeWas;

	private static bool _yielding;

	private static bool _lmbWas;

	private static bool _rmbWas;

	private static bool _backWas;

	private static bool _escWas;

	private static bool _zWas;

	private static bool _pauseWas;

	private static bool _ghostWas;

	private static DigitalInput? _ctrlKey;

	private static DigitalInput? _zKey;

	private static DigitalInput? _pauseKey;

	private static DigitalInput? _ghostKey;

	private static DigitalInput? _shiftKey;

	private static IPlatformWindow? _window;

	private static readonly HashSet<string> GameContexts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ToolContext", "GunToolContext", "PaintToolContext", "BlockPlacerContext", "GridPastingInputContext", "InteractorContext", "TerrainSculptorContext", "WaterHandContext", "GridCopyContext", "TurretMovementContext" };

	private static readonly HashSet<string> GameActionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ShootPrimary", "ShootSecondary" };

	public static string ToggleLabel => HubKeys.Label("toggle", "Keyboard::Numpad7");

	private static DigitalInput? Resolve(string name)
	{
		InputId? inputId = KeyboardInputs.TryGetInputFromName(name);
		if (inputId.HasValue)
		{
			InputId valueOrDefault = inputId.GetValueOrDefault();
			if (valueOrDefault.Type == InputType.Digital)
			{
				return new DigitalInput(valueOrDefault);
			}
		}
		Log.Write("Key " + name + " not found in KeyboardInputs.");
		return null;
	}

	public static bool IsSwallowed(Guid action)
	{
		return Swallowed.Contains(action);
	}

	public static void EnsureSubscribed()
	{
		if (_subscribed)
		{
			return;
		}
		Entity engine = Singleton<VRageCore>.Instance.Engine;
		InputEngineComponent inputEngineComponent = engine?.TryGet<InputEngineComponent>();
		if (inputEngineComponent != null)
		{
			LoadBindings();
			_ctrlKey = Resolve("Keyboard::Control");
			_zKey = Resolve("Keyboard::Z");
			_pauseKey = Resolve("Keyboard::Numpad8");
			_ghostKey = Resolve("Keyboard::Numpad9");
			_shiftKey = Resolve("Keyboard::Shift");
			if (!_shiftKey.HasValue)
			{
				Log.Write("Keyboard::Shift not found - Shift+LMB new route unavailable.");
			}
			inputEngineComponent.DeviceManager.OnBeforeProcessInput += OnInput;
			try
			{
				_window = engine.Single<IPlatformWindows>().Window;
			}
			catch (Exception ex)
			{
				Log.Write("No platform window (" + ex.Message + "); focus gating disabled.");
			}
			_subscribed = true;
			Log.Write("Input polling attached. Toggle = " + ToggleLabel + "; undo = Backspace (KeyboardInputs.Back) or Ctrl+Z (Keyboard::Control + Keyboard::Z); Numpad8 = overlay A/B.");
		}
	}

	private static void LoadBindings()
	{
		try
		{
			_003C_003Ey__InlineArray7<string> buffer = default;
			buffer[0] = AppContext.BaseDirectory;
			buffer[1] = "..";
			buffer[2] = "GameData";
			buffer[3] = "Vanilla";
			buffer[4] = "Content";
			buffer[5] = "MainMenuData";
			buffer[6] = "Input";
			string fullPath = Path.GetFullPath(Path.Combine(buffer));
			Dictionary<Guid, string> dictionary = new Dictionary<Guid, string>();
			Dictionary<Guid, List<string>> dictionary2 = new Dictionary<Guid, List<string>>();
			foreach (string item in Directory.EnumerateFiles(Path.Combine(fullPath, "Inputs"), "*.def"))
			{
				try
				{
					using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(item));
					if (!jsonDocument.RootElement.TryGetProperty("$Value", out var value))
					{
						continue;
					}
					string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(item);
					JsonElement value4;
					Guid result2;
					if (value.TryGetProperty("Actions", out var value2) && value2.ValueKind == JsonValueKind.Array)
					{
						foreach (JsonElement item2 in value2.EnumerateArray())
						{
							if (Guid.TryParse(item2.GetString(), out var result))
							{
								if (!dictionary2.TryGetValue(result, out var value3))
								{
									value3 = (dictionary2[result] = new List<string>());
								}
								value3.Add(fileNameWithoutExtension);
							}
						}
					}
					else if (value.TryGetProperty("Guid", out value4) && Guid.TryParse(value4.GetString(), out result2))
					{
						dictionary[result2] = (value.TryGetProperty("Name", out var value5) ? (value5.GetString() ?? fileNameWithoutExtension) : fileNameWithoutExtension);
					}
				}
				catch
				{
				}
			}
			using JsonDocument jsonDocument2 = JsonDocument.Parse(File.ReadAllText(Path.Combine(fullPath, "ActionControlMapping.def")));
			JsonElement property = jsonDocument2.RootElement.GetProperty("$Value").GetProperty("ControlsPerAction");
			List<string> list2 = new List<string>();
			foreach (JsonProperty item3 in property.EnumerateObject())
			{
				if (Guid.TryParse(item3.Name, out var result3))
				{
					string rawText = item3.Value.GetRawText();
					string text = (dictionary.TryGetValue(result3, out var value6) ? value6 : "?");
					dictionary2.TryGetValue(result3, out var value7);
					bool flag = (value7 != null && value7.Any(GameContexts.Contains)) || GameActionNames.Contains(text);
					string text2 = null;
					if (rawText.Contains("Keyboard::Back\""))
					{
						text2 = "Backspace";
					}
					else if (rawText.Contains("Keyboard::Z\"") && rawText.Contains("Keyboard::Control\"") && !rawText.Contains("Keyboard::Shift"))
					{
						text2 = "Ctrl+Z";
					}
					else if (rawText.Contains("Keyboard::Escape") && !rawText.Contains("Mouse::") && value7 != null && value7.Contains("MenuContext"))
					{
						text2 = "Escape (pause menu)";
					}
					else if ((rawText.Contains("Mouse::Left") || rawText.Contains("Mouse::Right")) & flag)
					{
						text2 = "mouse button, in-game context " + ((value7 == null) ? text : string.Join("/", value7));
					}
					if (text2 != null && Swallowed.Add(result3))
					{
						list2.Add($"{text} {result3} [{text2}]");
					}
				}
			}
			Log.Write($"Input: {Swallowed.Count} actions swallowed while the tool is on:\n  " + string.Join("\n  ", list2.Prepend("(built-in) ToolPrimary / ToolSecondary / ToolTertiary")));
		}
		catch (Exception ex)
		{
			Log.Write("Could not read the input definitions (" + ex.Message + "); swallowing only the built-in tool actions.");
		}
	}

	private static void OnInput(InputDeviceManager dm)
	{
		if (Tool.Stopped)
		{
			return;
		}
		long now = Perf.Now;
		try
		{
			OnInputCore(dm);
		}
		finally
		{
			Perf.Input(now);
		}
	}

	private static void OnInputCore(InputDeviceManager dm)
	{
		try
		{
			IInputDevice keyboard = dm.Keyboard;
			IInputDevice mouse = dm.Mouse;
			if (keyboard == null || mouse == null)
			{
				return;
			}
			bool flag = _window == null || (_window.IsActive && !_window.ShowCursor);
			bool digitalState = keyboard.GetDigitalState(ToggleKey);
			bool digitalState2 = mouse.GetDigitalState(MouseInputs.Left);
			bool digitalState3 = mouse.GetDigitalState(MouseInputs.Right);
			bool digitalState4 = keyboard.GetDigitalState(KeyboardInputs.Back);
			bool digitalState5 = keyboard.GetDigitalState(KeyboardInputs.Escape);
			DigitalInput? ctrlKey = _ctrlKey;
			bool flag2 = ctrlKey.HasValue && keyboard.GetDigitalState(ctrlKey.GetValueOrDefault());
			ctrlKey = _zKey;
			bool flag3 = ctrlKey.HasValue && keyboard.GetDigitalState(ctrlKey.GetValueOrDefault());
			ctrlKey = _pauseKey;
			bool flag4 = ctrlKey.HasValue && keyboard.GetDigitalState(ctrlKey.GetValueOrDefault());
			ctrlKey = _ghostKey;
			bool flag5 = ctrlKey.HasValue && keyboard.GetDigitalState(ctrlKey.GetValueOrDefault());
			ctrlKey = _shiftKey;
			Shift = ctrlKey.HasValue && keyboard.GetDigitalState(ctrlKey.GetValueOrDefault());
			bool active = Tool.Active;
			if (active && !_activeWas)
			{
				SE2PrototypePack.ModeLock.Take("sketch");
				_yielding = false;
			}
			if (active && !_yielding && SE2PrototypePack.ModeLock.HeldByOther("sketch"))
			{
				_yielding = true;
				Commands.Enqueue(Cmd.Toggle);
				Tool.WakeLoop();
			}
			if (!active)
			{
				_yielding = false;
				SE2PrototypePack.ModeLock.Release("sketch");
			}
			_activeWas = active;
			bool flag6 = active && !_yielding && (Hooks.Sketch?.On ?? false);
			Focused = flag;
			Modal = flag6 & flag;
			if (flag)
			{
				if (digitalState && !_toggleWas)
				{
					Commands.Enqueue(Cmd.Toggle);
					Tool.WakeLoop();
				}
				if (flag6)
				{
					if (digitalState2 && !_lmbWas)
					{
						Commands.Enqueue(Cmd.Click);
					}
					if (digitalState3 && !_rmbWas)
					{
						Commands.Enqueue(Cmd.Build);
					}
					if (digitalState4 && !_backWas)
					{
						Log.Write("Undo key pressed (Backspace)");
						Commands.Enqueue(Cmd.Undo);
					}
					if ((flag3 && !_zWas) & flag2)
					{
						Log.Write("Undo key pressed (Ctrl+Z)");
						Commands.Enqueue(Cmd.Undo);
					}
					if (flag4 && !_pauseWas)
					{
						Commands.Enqueue(Cmd.PauseOverlay);
					}
					if (flag5 && !_ghostWas)
					{
						Commands.Enqueue(Cmd.GhostToggle);
					}
					if (digitalState5 && !_escWas)
					{
						Commands.Enqueue(Cmd.Escape);
					}
				}
			}
			if (!flag && Tool.Active && ((digitalState4 && !_backWas) || ((flag3 && !_zWas) & flag2)))
			{
				Log.Write("Undo key edge seen while the window is not focused (ignored).");
			}
			_toggleWas = digitalState;
			_lmbWas = digitalState2;
			_rmbWas = digitalState3;
			_backWas = digitalState4;
			_escWas = digitalState5;
			_zWas = flag3;
			_pauseWas = flag4;
			_ghostWas = flag5;
		}
		catch (Exception value)
		{
			Tool.Once("input-fail", $"Input poll failed: {value}");
		}
	}
}

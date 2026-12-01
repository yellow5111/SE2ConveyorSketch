using System;
using System.Diagnostics;
using System.Threading;
using SE2Core;

namespace SE2ConveyorSketch.Game;

internal static class Perf
{
	private static long _inputCalls;

	private static long _inputTicks;

	private static long _dispCalls;

	private static long _dispTicks;

	private static long _uiApplies;

	private static long _uiTicks;

	private static long _uiMaxTicks;

	private static bool _wasOn;

	private static long _lastFrame;

	private static long _intervalSum;

	private static long _intervalMax;

	private static long _intervalCount;

	private static long _nextLog;

	public static long Now => Stopwatch.GetTimestamp();

	private static double Ms(long ticks)
	{
		return (double)ticks * 1000.0 / (double)Stopwatch.Frequency;
	}

	public static void Input(long start)
	{
		Interlocked.Increment(ref _inputCalls);
		Interlocked.Add(ref _inputTicks, Stopwatch.GetTimestamp() - start);
	}

	public static void Dispatch(long start)
	{
		Interlocked.Increment(ref _dispCalls);
		Interlocked.Add(ref _dispTicks, Stopwatch.GetTimestamp() - start);
	}

	public static void UiApply(long start)
	{
		long num = Stopwatch.GetTimestamp() - start;
		Interlocked.Increment(ref _uiApplies);
		Interlocked.Add(ref _uiTicks, num);
		if (num > Volatile.Read(in _uiMaxTicks))
		{
			Volatile.Write(ref _uiMaxTicks, num);
		}
	}

	public static void Restart()
	{
		_lastFrame = 0L;
		_nextLog = Environment.TickCount64 + 5000;
	}

	public static void Frame(bool toolOn, bool overlayPaused, bool sample = true)
	{
		long timestamp = Stopwatch.GetTimestamp();
		if (sample && _lastFrame != 0L)
		{
			long num = timestamp - _lastFrame;
			_intervalSum += num;
			_intervalCount++;
			if (num > _intervalMax)
			{
				_intervalMax = num;
			}
		}
		if (sample)
		{
			_lastFrame = timestamp;
		}
		bool flag = toolOn != _wasOn;
		if (flag || (toolOn && Environment.TickCount64 >= _nextLog))
		{
			string value = (flag ? ((_wasOn ? "ON" : "off") + " window ended, tool now " + (toolOn ? "ON" : "off")) : "ON");
			_wasOn = toolOn;
			_nextLog = Environment.TickCount64 + 5000;
			if (_intervalCount != 0L)
			{
				long value2 = Interlocked.Exchange(ref _inputCalls, 0L);
				long ticks = Interlocked.Exchange(ref _inputTicks, 0L);
				long value3 = Interlocked.Exchange(ref _dispCalls, 0L);
				long ticks2 = Interlocked.Exchange(ref _dispTicks, 0L);
				long num2 = Interlocked.Exchange(ref _uiApplies, 0L);
				long ticks3 = Interlocked.Exchange(ref _uiTicks, 0L);
				long ticks4 = Interlocked.Exchange(ref _uiMaxTicks, 0L);
				Log.Write($"Perf [{value}{(overlayPaused ? ", overlay paused" : "")}]: engine frame interval avg {Ms(_intervalSum) / (double)_intervalCount:0.0} ms, max {Ms(_intervalMax):0.0} ms ({_intervalCount} frames); overlay posted {Overlay.Submitted}, skipped {Overlay.SkippedRate} by 20Hz cap + {Overlay.SkippedUnchanged} unchanged(<1px); UI applies that ran {num2} avg {((num2 > 0) ? (Ms(ticks3) / (double)num2) : 0.0):0.00} ms max {Ms(ticks4):0.00} ms; input handler {value2} calls {Ms(ticks):0.0} ms total; Dispatch prefix {value3} calls {Ms(ticks2):0.0} ms total.");
				Overlay.Submitted = (Overlay.SkippedRate = (Overlay.SkippedUnchanged = 0));
				_intervalSum = (_intervalMax = (_intervalCount = 0L));
			}
		}
	}
}

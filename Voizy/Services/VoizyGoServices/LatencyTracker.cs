using System.Diagnostics;

namespace maui_blazor_template.Services;

/// <summary>
/// Tracks timing between hotkey release and downstream actions.
/// </summary>
public static class LatencyTracker
{
	private static readonly Stopwatch Stopwatch = new();

	public static void MarkHotkeyReleased()
	{
		Stopwatch.Restart();
	}

	public static long GetElapsedMillisecondsSinceRelease()
	{
		return Stopwatch.IsRunning ? Stopwatch.ElapsedMilliseconds : 0;
	}
}

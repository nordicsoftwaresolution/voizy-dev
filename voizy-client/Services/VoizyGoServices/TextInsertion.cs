using Serilog;
using System.Runtime.InteropServices;

namespace maui_blazor_template.Services;

/// <summary>
/// Inserts text into the currently focused window using the native SendInput API (Windows only).
/// </summary>
public sealed class TextInsertion
{
	private const int INPUT_KEYBOARD = 1;
	private const uint KEYEVENTF_KEYUP = 0x0002;
	private const uint KEYEVENTF_UNICODE = 0x0004;
	private const ushort VK_RETURN = 0x0D;

	public void InsertText(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			Log.Warning("TextInsertion: no text provided.");
			return;
		}

		if (!OperatingSystem.IsWindows())
		{
			Log.Warning("TextInsertion: unsupported platform.");
			return;
		}

		try
		{
			Log.Information("Start Text Insertion");
			SendUnicodeInput(text);
			var elapsedMs = LatencyTracker.GetElapsedMillisecondsSinceRelease();
			Log.Information("Done Text Insertion. Latency CTRL + WIN relese until text insertion done {ElapsedMs}ms", elapsedMs);
		}
		catch (Exception ex)
		{
			Log.Error(ex, "TextInsertion failed.");
		}
	}

	private static void SendUnicodeInput(string text)
	{
		// Normalize all newlines to \n.
		var normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
		var newlineCount = normalized.Count(c => c == '\n');
		var preview = normalized.Replace("\n", "\\n");
		if (preview.Length > 200)
		{
			preview = preview[..200] + "...";
		}
		// Log.Information("TextInsertion: preparing {Length} chars ({Newlines} newlines) preview=\"{Preview}\"", normalized.Length, newlineCount, preview);

		var inputs = new List<INPUT>(normalized.Length * 2 + newlineCount * 2);

		foreach (var ch in normalized)
		{
			if (ch == '\n')
			{
				// Enter key (down/up) via VK_RETURN
				inputs.Add(new INPUT
				{
					type = INPUT_KEYBOARD,
					U = new InputUnion
					{
						ki = new KEYBDINPUT
						{
							wVk = VK_RETURN,
							wScan = 0,
							dwFlags = 0,
							time = 0,
							dwExtraInfo = UIntPtr.Zero
						}
					}
				});

				inputs.Add(new INPUT
				{
					type = INPUT_KEYBOARD,
					U = new InputUnion
					{
						ki = new KEYBDINPUT
						{
							wVk = VK_RETURN,
							wScan = 0,
							dwFlags = KEYEVENTF_KEYUP,
							time = 0,
							dwExtraInfo = UIntPtr.Zero
						}
					}
				});

				continue;
			}

			var scan = (ushort)ch;

			// Key down
			inputs.Add(new INPUT
			{
				type = INPUT_KEYBOARD,
				U = new InputUnion
				{
					ki = new KEYBDINPUT
					{
						wVk = 0,
						wScan = scan,
						dwFlags = KEYEVENTF_UNICODE,
						time = 0,
						dwExtraInfo = UIntPtr.Zero
					}
				}
			});

			// Key up
			inputs.Add(new INPUT
			{
				type = INPUT_KEYBOARD,
				U = new InputUnion
				{
					ki = new KEYBDINPUT
					{
						wVk = 0,
						wScan = scan,
						dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP,
						time = 0,
						dwExtraInfo = UIntPtr.Zero
					}
				}
			});
		}

		var inputArray = inputs.ToArray();
		// Log.Information("TextInsertion: sending {Inputs} INPUT events", inputArray.Length);

		var sent = SendInput((uint)inputArray.Length, inputArray, Marshal.SizeOf<INPUT>());
		if (sent != inputArray.Length)
		{
			var err = Marshal.GetLastWin32Error();
			throw new InvalidOperationException($"SendInput sent {sent}/{inputArray.Length}. Win32Error={err}");
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct INPUT
	{
		public int type;
		public InputUnion U;
	}

	[StructLayout(LayoutKind.Explicit)]
	private struct InputUnion
	{
		[FieldOffset(0)] public MOUSEINPUT mi;
		[FieldOffset(0)] public KEYBDINPUT ki;
		[FieldOffset(0)] public HARDWAREINPUT hi;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MOUSEINPUT
	{
		public int dx;
		public int dy;
		public uint mouseData;
		public uint dwFlags;
		public uint time;
		public UIntPtr dwExtraInfo;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct KEYBDINPUT
	{
		public ushort wVk;
		public ushort wScan;
		public uint dwFlags;
		public uint time;
		public UIntPtr dwExtraInfo;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct HARDWAREINPUT
	{
		public uint uMsg;
		public ushort wParamL;
		public ushort wParamH;
	}

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
}

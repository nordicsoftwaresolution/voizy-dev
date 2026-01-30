using System.Diagnostics;
using System.Runtime.InteropServices;
using Serilog;

namespace maui_blazor_template.Services;

/// <summary>
/// Listens for the Ctrl + Win hotkey using a low-level keyboard hook.
/// Exposed as a singleton so UI components can react to the current state.
/// </summary>
public sealed class Hotkey : IDisposable
{
	private const int WH_KEYBOARD_LL = 13;
	private const int WM_KEYDOWN = 0x0100;
	private const int WM_KEYUP = 0x0101;
	private const int WM_SYSKEYDOWN = 0x0104;
	private const int WM_SYSKEYUP = 0x0105;
	private const int VK_LWIN = 0x5B;
	private const int VK_RWIN = 0x5C;
	private const int VK_LCONTROL = 0xA2;
	private const int VK_RCONTROL = 0xA3;

	private bool _started;
	private bool _controlDown;
	private bool _windowsDown;

#if WINDOWS
	private IntPtr _hookId = IntPtr.Zero;
	private LowLevelKeyboardProc? _proc;
#endif

	public event Action<bool>? CtrlWinChanged;

	public bool IsCtrlWinDown { get; private set; }

	public bool IsSupported => OperatingSystem.IsWindows();

	public void Start()
	{
		if (_started || !IsSupported)
		{
			Log.Information("Hotkey.Start() called but already started or not supported. Started: {_started}, Supported: {_isSupported}", _started, IsSupported);
			return;
		}

		_started = true;


#if WINDOWS
		_proc = HookCallback;
		_hookId = SetHook(_proc);
		if (_hookId == IntPtr.Zero)
		{
			Log.Error("Failed to set Windows hook. GetLastError: {ErrorCode}", Marshal.GetLastWin32Error());
		}
		else
		{
			
		}
#endif
	}

	public void Dispose()
	{
#if WINDOWS
		if (_hookId != IntPtr.Zero)
		{
			UnhookWindowsHookEx(_hookId);
			_hookId = IntPtr.Zero;
		}
#endif
	}

#if WINDOWS
	private IntPtr SetHook(LowLevelKeyboardProc proc)
	{
		using var curProcess = Process.GetCurrentProcess();
		using var curModule = curProcess.MainModule;

		return SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(curModule?.ModuleName), 0);
	}

	private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
	{
		if (nCode >= 0)
		{
			var message = (int)wParam;
			var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

			// Log key events for debugging (only for our target keys to avoid spam)
			if (hookStruct.vkCode == VK_LCONTROL || hookStruct.vkCode == VK_RCONTROL ||
				hookStruct.vkCode == VK_LWIN || hookStruct.vkCode == VK_RWIN)
			{
				Log.Debug("HookCallback: vkCode={VkCode}, message={Message}, controlDown={ControlDown}, windowsDown={WindowsDown}",
					hookStruct.vkCode, message, _controlDown, _windowsDown);
			}

			if (hookStruct.vkCode == VK_LCONTROL || hookStruct.vkCode == VK_RCONTROL)
			{
				if (message is WM_KEYDOWN or WM_SYSKEYDOWN)
				{
					_controlDown = true;
				}
				else if (message is WM_KEYUP or WM_SYSKEYUP)
				{
					_controlDown = false;
				}
				NotifyIfChanged();
			}
			else if (hookStruct.vkCode == VK_LWIN || hookStruct.vkCode == VK_RWIN)
			{
				if (message is WM_KEYDOWN or WM_SYSKEYDOWN)
				{
					_windowsDown = true;
				}
				else if (message is WM_KEYUP or WM_SYSKEYUP)
				{
					_windowsDown = false;
				}
				NotifyIfChanged();
			}
		}

		return CallNextHookEx(_hookId, nCode, wParam, lParam);
	}

	private void NotifyIfChanged()
	{
		var newState = _controlDown && _windowsDown;
		if (newState == IsCtrlWinDown)
		{
			return;
		}

		IsCtrlWinDown = newState;
		if (!IsCtrlWinDown)
		{
			LatencyTracker.MarkHotkeyReleased();
		}
		Log.Information(IsCtrlWinDown ? "----->CTRL + WIN Pressed<-----" : "CTRL + WIN Released");
		CtrlWinChanged?.Invoke(IsCtrlWinDown);
	}

	private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

	[StructLayout(LayoutKind.Sequential)]
	private struct KBDLLHOOKSTRUCT
	{
		public int vkCode;
		public int scanCode;
		public int flags;
		public int time;
		public IntPtr dwExtraInfo;
	}

	[DllImport("user32.dll", SetLastError = true)]
	private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UnhookWindowsHookEx(IntPtr hhk);

	[DllImport("user32.dll")]
	private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

	[DllImport("kernel32.dll", CharSet = CharSet.Auto)]
	private static extern IntPtr GetModuleHandle(string? lpModuleName);
#endif
}

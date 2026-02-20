using Microsoft.Extensions.DependencyInjection;
using Serilog;
using maui_blazor_template.Services;
using Microsoft.Maui.ApplicationModel;
using System.IO;

#if WINDOWS
using maui_blazor_template.WinUI;
using System.Runtime.InteropServices;
using System.Timers;
using Microsoft.UI.Windowing;
using WinRT.Interop;
#endif

namespace maui_blazor_template;

public partial class App : Microsoft.Maui.Controls.Application


{
#if DEBUG
	public const string AppTitle = "Voizy"; //Title in title bar
#else
	public const string AppTitle = "Voizy"; //Title in title bar
#endif

	private readonly IServiceProvider _serviceProvider;

#if WINDOWS
	private readonly System.Timers.Timer _deeplinkPollTimer;

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SetForegroundWindow(IntPtr hWnd);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

	[DllImport("user32.dll")]
	private static extern IntPtr GetForegroundWindow();

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

	private static readonly IntPtr HWND_TOPMOST = new(-1);
	private static readonly IntPtr HWND_NOTOPMOST = new(-2);
	private const uint SWP_NOMOVE = 0x0002;
	private const uint SWP_NOSIZE = 0x0001;

	private const int SW_RESTORE = 9;
#endif

	public App(IServiceProvider serviceProvider)
	{
		_serviceProvider = serviceProvider;
		WriteStartupTrace("App..ctor start");
		InitializeComponent();
		WriteStartupTrace("App..ctor after InitializeComponent");

#if WINDOWS
	

		_deeplinkPollTimer = new System.Timers.Timer(200);
		_deeplinkPollTimer.AutoReset = true;
		_deeplinkPollTimer.Elapsed += (_, _) =>
		{
			var pending = Program.PendingDeepLink;
			if (!string.IsNullOrWhiteSpace(pending))
			{
				Program.ClearPendingDeepLink();

				try
				{
					var uri = new Uri(pending);
					MainThread.BeginInvokeOnMainThread(() =>
					{
						OnAppLinkRequestReceived(uri);
					});
				}
				catch (Exception ex)
				{
					Log.Error(ex, "Failed to parse pending deeplink");
				}
			}
		};
		_deeplinkPollTimer.Start();
		WriteStartupTrace("App..ctor after deeplink timer start");
#endif
	}

	protected override Microsoft.Maui.Controls.Window CreateWindow(IActivationState? activationState)
	{
		WriteStartupTrace("App.CreateWindow start");

		var mainPage = _serviceProvider.GetRequiredService<MainPage>();
		WriteStartupTrace("App.CreateWindow got MainPage");
		var window = new Microsoft.Maui.Controls.Window(mainPage) { Title = AppTitle };
		WriteStartupTrace("App.CreateWindow created Window");

#if WINDOWS
		window.Created += (_, _) => {
	
			var mauiWin = Microsoft.Maui.Controls.Application.Current?.Windows?.FirstOrDefault();
			if (mauiWin?.Handler?.PlatformView is Microsoft.UI.Xaml.Window winuiWindow) {
				var hWnd = WindowNative.GetWindowHandle(winuiWindow);
				//Log.Information("HWND: 0x{HWnd:X}", hWnd.ToInt64());
			}
		};
#endif

		WriteStartupTrace("App.CreateWindow return");
		return window;
	}

	public new async void OnAppLinkRequestReceived(Uri uri)
	{
#if WINDOWS
		BringMainWindowToFrontWithRetry();
#endif

		try
		{
			if (uri.Scheme == "voizy" && uri.Host == "auth")
			{
				var authService = _serviceProvider.GetRequiredService<Authentication>();
				await authService.HandleAuthCallbackAsync(uri.ToString());
			}
			else
			{
				Log.Warning("Unknown deeplink received");
			}
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Auth handling failed");
		}

		base.OnAppLinkRequestReceived(uri);
	}

	private static void WriteStartupTrace(string message)
	{
		try
		{
			var path = Path.Combine(Path.GetTempPath(), "voizy-startup.log");
			File.AppendAllText(path, $"{DateTime.Now:O} {message}{Environment.NewLine}");
		}
		catch
		{
			// Ignore failures to keep startup resilient
		}
	}

#if WINDOWS
	private static async void BringMainWindowToFrontWithRetry()
	{
		for (int i = 1; i <= 10; i++) // ~2 sek
		{
			try
			{
				var mauiWin = Microsoft.Maui.Controls.Application.Current?.Windows?.FirstOrDefault();
				if (mauiWin == null)
				{
					Log.Warning("BringToFront {Try}: MAUI Window == null", i);
					await Task.Delay(200);
					continue;
				}

				if (mauiWin.Handler?.PlatformView is not Microsoft.UI.Xaml.Window winuiWindow)
				{
					Log.Warning("BringToFront {Try}: PlatformView not ready", i);
					await Task.Delay(200);
					continue;
				}

				var hWnd = WindowNative.GetWindowHandle(winuiWindow);
				if (hWnd == IntPtr.Zero)
				{
					Log.Warning("BringToFront {Try}: HWND == 0", i);
					await Task.Delay(200);
					continue;
				}

				// Restore + Activate
				var showOk = ShowWindow(hWnd, SW_RESTORE);
				var showErr = Marshal.GetLastWin32Error();

				SetWindowPos(hWnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
				SetWindowPos(hWnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);

				winuiWindow.Activate();

				// AppWindow: försök få den överst i Z-order
				try
				{
					var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hWnd);
					var appWindow = AppWindow.GetFromWindowId(windowId);
					appWindow?.MoveInZOrderAtTop();
					appWindow?.Show();
				}
				catch (Exception ex)
				{
					Log.Warning(ex, "BringToFront {Try}: AppWindow step failed", i);
				}

				// Foreground (kan blockas av Windows)
				var fgOk = SetForegroundWindow(hWnd);
				var fgErr = Marshal.GetLastWin32Error();

				var fgNow = GetForegroundWindow();

				return;
			}
			catch (Exception ex)
			{
				Log.Error(ex, "BringToFront {Try} failed", i);
			}

			await Task.Delay(200);
		}

		Log.Error("BringToFront FAILED after retries");
	}
#endif
}




























































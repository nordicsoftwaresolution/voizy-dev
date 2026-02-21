using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using maui_blazor_template.Services;
using maui_blazor_template.Services.MeetingRecordingServices;
using maui_blazor_template.Services.MeetingRecordingServices.Database;
using maui_blazor_template.Services.RecordingServices;
using System.IO;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace maui_blazor_template;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		// Configure Serilog logging BEFORE building the app
		LoggingService.ConfigureLogging(App.AppTitle);

		WriteStartupTrace("MauiProgram.CreateMauiApp start");

		// Log app starting as early as possible
		Log.Information("--------------------------------------------> App starting <--------------------------------------------");
		
#if DEBUG
		Log.Information("Build configuration: DEBUG");
#else
		Log.Information("Build configuration: RELEASE");
#endif

		// Note: UpdateService will be called after DI container is built

		WriteStartupTrace("MauiProgram.CreateMauiApp before CreateBuilder");
		var builder = MauiApp.CreateBuilder();
		WriteStartupTrace("MauiProgram.CreateMauiApp after CreateBuilder");
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
			});

		builder.Services.AddMauiBlazorWebView();
		builder.Services.AddSingleton<MainPage>();
		builder.Services.AddSingleton<Hotkey>();
		builder.Services.AddSingleton<Settings>();
		builder.Services.AddSingleton<TextInsertion>();
		//builder.Services.AddSingleton<AudioCapture>();
		builder.Services.AddSingleton<MicrophoneService>();
		builder.Services.AddSingleton<WebSocketService>();
		builder.Services.AddSingleton<SystemAudioCapture>();
		builder.Services.AddSingleton<MicAudioCapture>();
		builder.Services.AddSingleton<DictionaryInsertJson>();
		builder.Services.AddSingleton<DictionaryReadJson>();
		builder.Services.AddSingleton<DictionaryDeleteJson>();
		builder.Services.AddSingleton<DictionarySelect>();
		builder.Services.AddSingleton<Dictionary>();
		builder.Services.AddSingleton<DictationSelect>();
		builder.Services.AddSingleton<DictationDelete>();
		builder.Services.AddSingleton<DictationInsert>();
		builder.Services.AddSingleton<RecordingCallsSelect>();
		builder.Services.AddSingleton<RecordingCallsDelete>();
		builder.Services.AddSingleton<RecordingCallsUpdate>();
		builder.Services.AddSingleton<MeetingSelect>();
		builder.Services.AddSingleton<MeetingDatabaseUpdate>();
		builder.Services.AddSingleton<MeetingDatabaseDelete>();
		builder.Services.AddSingleton<DocumentDownload>();
		builder.Services.AddSingleton<Authentication>();
		builder.Services.AddSingleton<ProfileData>();
		builder.Services.AddSingleton<UserData>();
		builder.Services.AddSingleton<UpdateService>();

		// Configure logging to use Serilog
		builder.Logging.ClearProviders();
		builder.Logging.AddSerilog(dispose: true);

#if DEBUG
		builder.Services.AddBlazorWebViewDeveloperTools();
#endif

		WriteStartupTrace("MauiProgram.CreateMauiApp before Build");
		var app = builder.Build();
		WriteStartupTrace("MauiProgram.CreateMauiApp after Build");

		// Ensure audio capture subscribes to hotkey events on startup.
		WriteStartupTrace("MauiProgram.CreateMauiApp before AudioCapture GetService");
		_ = app.Services.GetService<AudioCapture>();
		WriteStartupTrace("MauiProgram.CreateMauiApp after AudioCapture GetService");

		// Start the hotkey service globally so CTRL+WIN works on all pages
		WriteStartupTrace("MauiProgram.CreateMauiApp before Hotkey GetService");
		var hotkey = app.Services.GetService<Hotkey>();
		WriteStartupTrace("MauiProgram.CreateMauiApp after Hotkey GetService");
		if (hotkey != null && hotkey.IsSupported)
		{
			WriteStartupTrace("MauiProgram.CreateMauiApp before Hotkey.Start");
			try
			{
				hotkey.Start();
				WriteStartupTrace("MauiProgram.CreateMauiApp after Hotkey.Start");
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to start hotkey service");
			}
		}

		// Initialize authentication service (fire-and-forget)
		WriteStartupTrace("MauiProgram.CreateMauiApp before Authentication GetService");
		var authService = app.Services.GetService<Authentication>();
		WriteStartupTrace("MauiProgram.CreateMauiApp after Authentication GetService");
		if (authService != null)
		{
			try
			{
				authService.InitializeAsync();
				WriteStartupTrace("MauiProgram.CreateMauiApp after Authentication.InitializeAsync");
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to initialize authentication service");
			}
		}

		// Initialize user data service to log device ID
		WriteStartupTrace("MauiProgram.CreateMauiApp before UserData GetService");
		_ = app.Services.GetService<UserData>();
		WriteStartupTrace("MauiProgram.CreateMauiApp after UserData GetService");

		// Initialize profile data service AFTER user is authenticated
		WriteStartupTrace("MauiProgram.CreateMauiApp before ProfileData GetService");
		var profileData = app.Services.GetService<ProfileData>();
		WriteStartupTrace("MauiProgram.CreateMauiApp after ProfileData GetService");
		if (profileData != null && authService != null)
		{
			// Wait for user to become authenticated, then load profile data
			authService.AuthStateChanged += async (authState) =>
			{
				if (authState == AuthState.SignedIn)
				{
                    try
                    {
                        await profileData.LoadProfileDataAsync();

                        // Now that profile data is loaded, upload yesterday's log if in release mode
#if !DEBUG
						await LoggingService.UploadYesterdayLogAsync(App.AppTitle);
#endif
					}
					catch (Exception ex)
					{
						Log.Error(ex, "Failed to initialize profile data after authentication");
					}
				}
			};
		}

		// Initialize update service to log current version and check for new versions
		WriteStartupTrace("MauiProgram.CreateMauiApp before UpdateService GetService");
		var updateService = app.Services.GetService<UpdateService>();
		WriteStartupTrace("MauiProgram.CreateMauiApp after UpdateService GetService");
		if (updateService != null)
		{
			try
			{
				_ = updateService.LogVersionAndLatestReleaseAsync();
				WriteStartupTrace("MauiProgram.CreateMauiApp after UpdateService.LogVersionAndLatestReleaseAsync");
			}
			catch (Exception ex)
			{
				Log.Error(ex, "Failed to initialize update service");
			}
		}

		// Set ProfileData for logging service (reuse the already retrieved instance)
		if (profileData != null)
		{
			LoggingService.SetProfileData(profileData);
		}

		// Register voizy URL protocol for Supabase authentication (Windows only)
		WriteStartupTrace("MauiProgram.CreateMauiApp before RegisterVoizyProtocol");
		RegisterVoizyProtocol();
		WriteStartupTrace("MauiProgram.CreateMauiApp after RegisterVoizyProtocol");

		// Ensure Serilog is properly shut down when the app exits
		WriteStartupTrace("MauiProgram.CreateMauiApp before ProcessExit hook");
		AppDomain.CurrentDomain.ProcessExit += (s, e) => LoggingService.Shutdown();
		WriteStartupTrace("MauiProgram.CreateMauiApp after ProcessExit hook");

		WriteStartupTrace("MauiProgram.CreateMauiApp return app");
		return app;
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

	private static void RegisterVoizyProtocol()
	{
#if WINDOWS
		try
		{
			// Get the current executable path
			string? exePath = Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
			if (string.IsNullOrEmpty(exePath))
			{
				Log.Error("Could not determine executable path for voizy protocol registration");
				return;
			}

			// Register custom URL protocol "voizy" for Supabase authentication
			// This creates: HKEY_CURRENT_USER\Software\Classes\voizy
			using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\voizy"))
			{
				if (key != null)
				{
					// Set default value (description)
					key.SetValue(null, "URL:voizy Protocol");

					// Set URL Protocol flag (empty string indicates this is a URL protocol)
					key.SetValue("URL Protocol", "");

					// Create shell\open\command subkey for the default action
					using (var commandKey = key.CreateSubKey(@"shell\open\command"))
					{
						if (commandKey != null)
						{
							// Set the command to run the app with the URL parameter
							// Format: "path\to\app.exe" "%1"
							commandKey.SetValue(null, $@"""{exePath}"" ""%1""");
						}
					}

				
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error(ex, "Failed to register 'voizy' URL protocol in registry");
		}
#endif
	}
}

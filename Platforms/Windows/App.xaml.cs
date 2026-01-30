using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace maui_blazor_template.WinUI;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : MauiWinUIApplication
{
    /// <summary>
    /// The main window of the application, exposed for single-instance handling.
    /// </summary>
    public Microsoft.UI.Xaml.Window? MainWindow { get; private set; }

    /// <summary>
    /// Initializes the singleton application object.
    /// </summary>
    public App()
    {
        this.InitializeComponent();
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    /// <summary>
    /// Called when the application is launched.
    /// </summary>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);

        // Store reference to main window for single-instance handling
        MainWindow = Microsoft.Maui.MauiWinUIApplication.Current.Application.Windows[0].Handler?.PlatformView as Microsoft.UI.Xaml.Window;

        // Handle protocol activation on initial launch
        HandleActivation();
    }

    /// <summary>
    /// Handles activation arguments (for protocol/deeplink handling on initial launch).
    /// </summary>
    private void HandleActivation()
    {
        var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();

        if (activatedArgs.Kind == ExtendedActivationKind.Protocol)
        {
            var protocolArgs = activatedArgs.Data as Windows.ApplicationModel.Activation.IProtocolActivatedEventArgs;
            if (protocolArgs != null)
            {
                var uri = protocolArgs.Uri;

                // Use dispatcher to ensure we're on the right thread
                MainWindow?.DispatcherQueue.TryEnqueue(() =>
                {
                    (Microsoft.Maui.Controls.Application.Current as maui_blazor_template.App)?.OnAppLinkRequestReceived(uri);
                });
            }
        }
    }
}

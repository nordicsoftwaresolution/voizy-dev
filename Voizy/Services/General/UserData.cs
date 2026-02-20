using Serilog;

namespace maui_blazor_template.Services;

public class UserData
{
    // Public property to access device ID throughout the app
    public string? DeviceId { get; private set; }

    public UserData()
    {
        LogDeviceId();
    }

    private void LogDeviceId()
    {
        try
        {
            // Get the computer/device name for Windows
            DeviceId = Environment.MachineName;
            Log.Information("User device ID: {DeviceId}", DeviceId);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to retrieve user device ID");
        }
    }
}
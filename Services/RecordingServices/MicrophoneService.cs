using NAudio.Wave;
using System.Collections.ObjectModel;
using Serilog;

namespace maui_blazor_template.Services;

public class MicrophoneService
{
    public ObservableCollection<MicrophoneDevice> GetAvailableMicrophones()
    {
        var devices = new ObservableCollection<MicrophoneDevice>();

        try
        {
            for (int i = 0; i < WaveIn.DeviceCount; i++)
            {
                try
                {
                    var capabilities = WaveIn.GetCapabilities(i);
                    devices.Add(new MicrophoneDevice
                    {
                        Id = i.ToString(),
                        Name = capabilities.ProductName,
                        Channels = capabilities.Channels,
                        IsDefault = i == 0 // WaveIn defaults to device 0
                    });
                }
                catch (Exception ex)
                {
                    // Some devices might fail to enumerate, skip them
                    Console.WriteLine($"Failed to get capabilities for device {i}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to enumerate audio devices: {ex.Message}");
        }

        return devices;
    }
}

public class MicrophoneDevice
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Channels { get; set; }
    public bool IsDefault { get; set; }
}

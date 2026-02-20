using Microsoft.UI.Dispatching;
using Velopack;
using Serilog;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace maui_blazor_template.WinUI;

public static class Program
{
    private const string PipeName = "voizy-deeplink-pipe";
    public static string? PendingDeepLink { get; private set; }
    public static void ClearPendingDeepLink() => PendingDeepLink = null;

    [STAThread]
    public static void Main(string[] args)
    {
        void Trace(string msg)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "voizy-deeplink.log"),
                    $"{DateTime.Now:O} {msg}\n");
            }
            catch { }
        }

        Trace("Process start");
        Trace($"Args.Length={args.Length}");
        if (args.Length > 0) Trace($"Args[0]={args[0]}");

        // 1) Om detta är en deeplink-launch: försök skicka till redan körande instans via pipe och exit
        if (args.Length > 0 &&
            args[0].StartsWith("voizy://", StringComparison.OrdinalIgnoreCase))
        {
            if (TrySendToRunningInstance(args[0], Trace))
            {
                Trace("Sent deeplink to running instance. Exiting.");
                return;
            }

            // Om ingen instans lyssnar (första launch), spara pending så App kan plocka upp
            PendingDeepLink = args[0];
            Trace($"No listener. PendingDeepLink set (first launch): {PendingDeepLink}");
        }

        // 2) Starta pipe-server i huvudinstansen (så tidigt som möjligt)
        StartPipeServer(Trace);

        Log.Information("App started");

        VelopackApp.Build().Run();
        WinRT.ComWrappersSupport.InitializeComWrappers();

        Microsoft.UI.Xaml.Application.Start((p) =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);

            new App();
        });
    }

    private static bool TrySendToRunningInstance(string url, Action<string> trace)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(150); // kort timeout
            var bytes = Encoding.UTF8.GetBytes(url);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch (Exception ex)
        {
            trace("TrySendToRunningInstance failed: " + ex.Message);
            return false;
        }
    }

    private static void StartPipeServer(Action<string> trace)
    {
        // En enkel bakgrundstråd som alltid lyssnar efter nya deeplinks
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

                    server.WaitForConnection();

                    using var ms = new MemoryStream();
                    server.CopyTo(ms);
                    var url = Encoding.UTF8.GetString(ms.ToArray());

                    trace($"Pipe received: {url}");

                    if (!string.IsNullOrWhiteSpace(url) &&
                        url.StartsWith("voizy://", StringComparison.OrdinalIgnoreCase))
                    {
                        PendingDeepLink = url;
                        trace($"PendingDeepLink set from pipe: {PendingDeepLink}");
                    }
                }
                catch (Exception ex)
                {
                    trace("Pipe server error: " + ex.Message);
                }
            }
        });

        t.IsBackground = true;
        t.Start();
        trace("Pipe server started");
    }
}

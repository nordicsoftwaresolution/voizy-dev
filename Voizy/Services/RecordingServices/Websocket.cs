using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace maui_blazor_template.Services.RecordingServices;

public class WebSocketService : IAsyncDisposable
{
    private static readonly Uri ServerUri = new("ws://46.62.232.48/ws/recording");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ClientWebSocket? _socket;

    public async Task ConnectAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_socket?.State == WebSocketState.Open)
            {
                return;
            }

            _socket?.Dispose();
            _socket = new ClientWebSocket();
            await _socket.ConnectAsync(ServerUri, CancellationToken.None);
            Log.Information("WebSocket connected: {Uri}", ServerUri);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to connect WebSocket");
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task CloseAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_socket == null)
            {
                return;
            }

            if (_socket.State == WebSocketState.Open || _socket.State == WebSocketState.CloseReceived)
            {
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client stop", CancellationToken.None);
            }

            _socket.Dispose();
            _socket = null;
            Log.Information("WebSocket closed");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to close WebSocket");
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
    }
}

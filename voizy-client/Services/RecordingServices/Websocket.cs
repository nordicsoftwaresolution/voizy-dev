// File handles WebSocket connection, session meta and routes to service wasapi.cs

using System.Net.WebSockets;
using System.Text;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using maui_blazor_template.Services;

namespace maui_blazor_template.Services.RecordingServices;

public class WebSocketService : IAsyncDisposable
{
    private static readonly Uri ServerUri = new("ws://46.62.232.48/ws/recording");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly UserData _userData;
    private ClientWebSocket? _socket;

    public WebSocketService(UserData userData)
    {
        _userData = userData;
    }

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
            Log.Information("-------------------------------->WebSocket connected: {Uri}<--------------------------------", ServerUri);

            var sessionMeta = new SessionMeta(
                Type: "session_meta",
                SessionId: Guid.NewGuid().ToString("N"),
                UserDeviceId: _userData.DeviceId ?? "unknown"
            );

            var payload = JsonSerializer.Serialize(sessionMeta);
            var bytes = Encoding.UTF8.GetBytes(payload);
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
            Log.Information("WebSocket session meta: {SessionMeta}", payload);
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
                try
                {
                    await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client stop", CancellationToken.None);
                }
                catch (WebSocketException ex)
                {
                    Log.Information(ex, "WebSocket closed by remote");
                }
                catch (IOException ex)
                {
                    Log.Information(ex, "WebSocket closed by remote");
                }
            }

            _socket.Dispose();
            _socket = null;
            Log.Information("-------------------------------->WebSocket closed<--------------------------------");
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

    public bool IsOpen => _socket?.State == WebSocketState.Open;

    public async Task SendBinaryAsync(byte[] payload, CancellationToken cancellationToken = default)
    {
        if (_socket == null || _socket.State != WebSocketState.Open)
        {
            return;
        }

        await _socket.SendAsync(payload, WebSocketMessageType.Binary, true, cancellationToken);
    }

    public async Task SendTextAsync(string payload, CancellationToken cancellationToken = default)
    {
        if (_socket == null || _socket.State != WebSocketState.Open)
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(payload);
        await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
    }

    private sealed record SessionMeta(string Type, string SessionId, string UserDeviceId);
}

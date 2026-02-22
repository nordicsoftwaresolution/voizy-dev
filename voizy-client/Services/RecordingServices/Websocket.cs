// This file handles WebSocket connection, session metadata and routes to service wasapi.cs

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
    private readonly ProfileData _profileData;
    private ClientWebSocket? _socket;

    public WebSocketService(UserData userData, ProfileData profileData)
    {
        _userData = userData;
        _profileData = profileData;
    }

    public async Task ConnectAsync(string? recordingTemplate = null, string? recordingName = null)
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
                UserDeviceId: _userData.DeviceId ?? "unknown",
                UserName: _profileData.GetUserName(),
                UserUid: _profileData.GetUserUid(),
                RecordingTemplate: recordingTemplate,
                RecordingName: string.IsNullOrWhiteSpace(recordingName) ? "Namnge din inspelning" : recordingName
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
                    Log.Information("Client Close Frame Sent");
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

    public async Task SendFramedChunkAsync(string metadataJson, byte[] payload, CancellationToken cancellationToken = default)
    {
        if (_socket == null || _socket.State != WebSocketState.Open)
        {
            return;
        }

        var metadataBytes = Encoding.UTF8.GetBytes(metadataJson);
        var headerSize = 12;
        var totalLength = headerSize + metadataBytes.Length + payload.Length;
        var frame = new byte[totalLength];

        // Header: [0..3] magic "VZ01", [4..7] metadata length, [8..11] payload length
        frame[0] = (byte)'V';
        frame[1] = (byte)'Z';
        frame[2] = (byte)'0';
        frame[3] = (byte)'1';
        Buffer.BlockCopy(BitConverter.GetBytes(metadataBytes.Length), 0, frame, 4, 4);
        Buffer.BlockCopy(BitConverter.GetBytes(payload.Length), 0, frame, 8, 4);
        Buffer.BlockCopy(metadataBytes, 0, frame, headerSize, metadataBytes.Length);
        Buffer.BlockCopy(payload, 0, frame, headerSize + metadataBytes.Length, payload.Length);

        await _socket.SendAsync(frame, WebSocketMessageType.Binary, true, cancellationToken);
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

    public async Task SendEndRecordingCommandAsync(CancellationToken cancellationToken = default)
    {
        var command = JsonSerializer.Serialize(new
        {
            type = "end_recording"
        });

        Log.Information("Klient skickar stoppsignal till servern: {Command}", command);
        await SendTextAsync(command, cancellationToken);
    }

    public async Task WaitForServerCloseAsync(CancellationToken cancellationToken = default)
    {
        if (_socket == null)
        {
            return;
        }

        var buffer = new byte[128];
        var segment = new ArraySegment<byte>(buffer);
        try
        {
            while ((_socket.State == WebSocketState.Open || _socket.State == WebSocketState.CloseReceived) &&
                   !cancellationToken.IsCancellationRequested)
            {
                var result = await _socket.ReceiveAsync(segment, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    Log.Information(
                        "Server Close Frame Received: {Status} {Description}",
                        result.CloseStatus,
                        result.CloseStatusDescription);

                    await CloseAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            Log.Information("Väntan på serverns close-frame avbröts");
        }
        catch (WebSocketException ex)
        {
            Log.Error(ex, "Fel vid väntan på serverts close-frame");
        }
        catch (IOException ex)
        {
            Log.Error(ex, "IO-fel vid väntan på serverns close-frame");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
    }

    private sealed record SessionMeta(string Type, string SessionId, string UserDeviceId, string? UserName, string? UserUid, string? RecordingTemplate, string RecordingName);
}

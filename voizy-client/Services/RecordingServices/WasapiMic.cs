using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Serilog;

namespace maui_blazor_template.Services.RecordingServices;

public sealed class MicAudioCapture
{
    private MMDeviceEnumerator? _deviceEnumerator;
    private MMDevice? _device;
    private AudioClient? _audioClient;
    private AudioCaptureClient? _captureClient;
    private EventWaitHandle? _captureEvent;
    private Thread? _captureThread;
    private Channel<ChunkMessage>? _channel;
    private Task? _sendTask;
    private CancellationTokenSource? _cts;
    private WebSocketService? _webSocketService;
    private long _startTimestamp;
    private double _timestampFactor;
    private bool _formatSent;
    private WaveFormat? _waveFormat;
    private readonly List<ChunkMessage> _bufferedChunks = new();
    private static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00AA00389B71");
    private sealed record ChunkMessage(byte[] Payload, string Metadata);
    private sealed record ChunkMetadata(
        int StreamId,
        long TimestampMs,
        int Bytes,
        long Frames,
        int SampleRate,
        int BitsPerSample,
        int Channels,
        string Encoding);

    public Task StartAsync(
        WebSocketService webSocketService,
        long? startTimestampOverride = null,
        string? microphoneDeviceId = null)
    {
        if (_audioClient != null)
        {
            return Task.CompletedTask;
        }

        _webSocketService = webSocketService;
        _cts = new CancellationTokenSource();
        _channel = Channel.CreateUnbounded<ChunkMessage>();
        _startTimestamp = startTimestampOverride ?? System.Diagnostics.Stopwatch.GetTimestamp();
        _timestampFactor = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _formatSent = false;

        _sendTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var chunk in _channel.Reader.ReadAllAsync(_cts.Token))
                {
                    if (_webSocketService?.IsOpen == true)
                    {
                        await _webSocketService.SendFramedChunkAsync(chunk.Metadata, chunk.Payload, _cts.Token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown.
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Mic audio send loop failed");
            }
        }, _cts.Token);

        _deviceEnumerator = new MMDeviceEnumerator();
        _device = ResolveCaptureDevice(_deviceEnumerator, microphoneDeviceId);
        _audioClient = _device.AudioClient;
        _waveFormat = _audioClient.MixFormat;
        var format = _waveFormat;
        var encoding = format.Encoding.ToString();
        if (format is WaveFormatExtensible ext)
        {
            if (ext.SubFormat == IeeeFloatSubFormat)
            {
                encoding = "IeeeFloat";
            }
            else
            {
                encoding = ext.SubFormat.ToString();
            }
        }

        var formatJson = JsonSerializer.Serialize(new
        {
            stream = "mic",
            stream_id = 2,
            sample_rate = format.SampleRate,
            bits_per_sample = format.BitsPerSample,
            channels = format.Channels,
            encoding = encoding
        });
        Log.Information("Mic audio format: {FormatJson}", formatJson);
        _ = SendFormatAsync(formatJson);

        _audioClient.Initialize(
            AudioClientShareMode.Shared,
            AudioClientStreamFlags.EventCallback,
            10000000,
            0,
            _waveFormat,
            Guid.Empty);

        _captureEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
        _audioClient.SetEventHandle(_captureEvent.SafeWaitHandle.DangerousGetHandle());
        _captureClient = _audioClient.AudioCaptureClient;
        _audioClient.Start();

        _captureThread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "MicAudioCaptureLoop"
        };
        _captureThread.Start();

        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_audioClient == null)
        {
            return;
        }

        try
        {
            Log.Information("Mic StopAsync: stoppar AudioClient");
            _audioClient.Stop();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to stop mic audio capture");
        }

        if (_channel != null)
        {
            Log.Information("Mic StopAsync: markerar channel complete");
            _channel.Writer.TryComplete();
        }

        if (_sendTask != null)
        {
            try
            {
                Log.Information("Mic StopAsync: väntar på send-loop att tömma buffert");
                await _sendTask;
                Log.Information("Mic StopAsync: send-loop klar");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Mic audio send loop failed to complete");
            }
        }

        Log.Information("Mic StopAsync: cleanup start");
        Cleanup();
        Log.Information("Mic StopAsync: cleanup klar");
    }

    private void CaptureLoop()
    {
        if (_audioClient == null || _captureClient == null || _captureEvent == null)
        {
            return;
        }

        var cancelHandle = _cts?.Token.WaitHandle;
        WaitHandle[] waitHandles = cancelHandle == null
            ? new[] { _captureEvent }
            : new[] { _captureEvent, cancelHandle };
        const int pollTimeoutMs = 10;

        while (_cts != null && !_cts.IsCancellationRequested)
        {
            var signaled = WaitHandle.WaitAny(waitHandles, pollTimeoutMs);
            if (cancelHandle != null && signaled == 1 || (_cts?.IsCancellationRequested ?? false))
            {
                break;
            }

            try
            {
                ProcessCaptureData();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Mic audio capture loop failed");
            }
        }
    }

    private void ProcessCaptureData()
    {
        if (_captureClient == null || _waveFormat == null)
        {
            return;
        }

        while (true)
        {
            int packetSize = _captureClient.GetNextPacketSize();
            if (packetSize == 0)
            {
                break;
            }

            IntPtr data = _captureClient.GetBuffer(
                out int frames,
                out AudioClientBufferFlags flags,
                out long _,
                out long _);

            var byteCount = frames * _waveFormat.BlockAlign;
            var payload = new byte[byteCount];

            if ((flags & AudioClientBufferFlags.Silent) == AudioClientBufferFlags.Silent)
            {
                Array.Clear(payload, 0, payload.Length);
            }
            else
            {
                Marshal.Copy(data, payload, 0, payload.Length);
            }

            _captureClient.ReleaseBuffer(frames);

            var ticks = System.Diagnostics.Stopwatch.GetTimestamp() - _startTimestamp;
            var timestampMs = (long)(ticks * _timestampFactor);
            var metadata = JsonSerializer.Serialize(new ChunkMetadata(
                StreamId: 2,
                TimestampMs: timestampMs,
                Bytes: payload.Length,
                Frames: frames,
                SampleRate: _waveFormat.SampleRate,
                BitsPerSample: _waveFormat.BitsPerSample,
                Channels: _waveFormat.Channels,
                Encoding: _waveFormat.Encoding.ToString()));

            Log.Information(
                "Mic PCM chunk: bytes={Bytes} frames={Frames} rate={Rate} bits={Bits} channels={Channels} encoding={Encoding} timestampMs={TimestampMs}",
                payload.Length,
                frames,
                _waveFormat.SampleRate,
                _waveFormat.BitsPerSample,
                _waveFormat.Channels,
                _waveFormat.Encoding.ToString(),
                timestampMs);

            if (_formatSent)
            {
                EnqueueChunk(payload, metadata);
                continue;
            }

            _bufferedChunks.Add(new ChunkMessage(payload, metadata));
        }
    }

    private static MMDevice ResolveCaptureDevice(
        MMDeviceEnumerator enumerator,
        string? microphoneDeviceId)
    {
        string? targetName = null;
        if (!string.IsNullOrWhiteSpace(microphoneDeviceId) &&
            int.TryParse(microphoneDeviceId, out var deviceIndex))
        {
            if (deviceIndex >= 0 && deviceIndex < WaveIn.DeviceCount)
            {
                var caps = WaveIn.GetCapabilities(deviceIndex);
                targetName = caps.ProductName;
            }
        }

        if (!string.IsNullOrWhiteSpace(targetName))
        {
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                if (device.FriendlyName.Contains(targetName, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Information("Mic device selected: {DeviceName}", device.FriendlyName);
                    return device;
                }
            }
        }

        var fallback = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        Log.Information("Mic device fallback: {DeviceName}", fallback.FriendlyName);
        return fallback;
    }

    private void Cleanup()
    {
        _cts?.Cancel();

        _captureThread?.Join(TimeSpan.FromSeconds(2));
        _captureThread = null;

        _captureEvent?.Dispose();
        _captureEvent = null;

        _captureClient = null;

        _audioClient?.Dispose();
        _audioClient = null;

        _device?.Dispose();
        _device = null;

        _deviceEnumerator?.Dispose();
        _deviceEnumerator = null;

        _cts?.Dispose();
        _cts = null;
        _channel = null;
        _sendTask = null;
        _webSocketService = null;
        _bufferedChunks.Clear();
        _waveFormat = null;
    }

    private async Task SendFormatAsync(string formatJson)
    {
        if (_webSocketService == null)
        {
            return;
        }

        try
        {
            await _webSocketService.SendTextAsync(formatJson, _cts?.Token ?? CancellationToken.None);
            _formatSent = true;

            if (_channel == null)
            {
                return;
            }

            foreach (var chunk in _bufferedChunks)
            {
                _channel.Writer.TryWrite(chunk);
            }

            _bufferedChunks.Clear();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to send mic audio format");
        }
    }

    private void EnqueueChunk(byte[] payload, string metadata)
    {
        var chunk = new ChunkMessage(payload, metadata);
        _channel?.Writer.TryWrite(chunk);
    }
}

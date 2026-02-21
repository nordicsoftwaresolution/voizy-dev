using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using NAudio.Wave;
using Serilog;
using System.Text.Json;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace maui_blazor_template.Services.RecordingServices;

public sealed class SystemAudioCapture
{
    private MMDeviceEnumerator? _deviceEnumerator;
    private MMDevice? _device;
    private AudioClient? _audioClient;
    private AudioCaptureClient? _captureClient;
    private AudioClient? _renderClient;
    private AudioRenderClient? _renderAudio;
    private Thread? _renderThread;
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

    public Task StartAsync(WebSocketService webSocketService, long? startTimestampOverride = null)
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
                Log.Error(ex, "System audio send loop failed");
            }
        }, _cts.Token);

        _deviceEnumerator = new MMDeviceEnumerator();
        _device = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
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
            stream = "system",
            stream_id = 1,
            sample_rate = format.SampleRate,
            bits_per_sample = format.BitsPerSample,
            channels = format.Channels,
            encoding = encoding
        });
        Log.Information("System audio format: {FormatJson}", formatJson);
        _ = SendFormatAsync(formatJson);
        _audioClient.Initialize(
            AudioClientShareMode.Shared,
            AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback,
            10000000,
            0,
            _waveFormat,
            Guid.Empty);

        InitializeSilenceRenderer();

        _captureEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
        _audioClient.SetEventHandle(_captureEvent.SafeWaitHandle.DangerousGetHandle());
        _captureClient = _audioClient.AudioCaptureClient;
        _audioClient.Start();

        _captureThread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "SystemAudioCaptureLoop"
        };
        _captureThread.Start();

        return Task.CompletedTask;
    }

    public async Task StopAsync(bool sendEndRecording = true)
    {
        if (_audioClient == null)
        {
            return;
        }

        try
        {
            Log.Information("StopAsync: stoppar AudioClient");
            _audioClient.Stop();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to stop system audio capture");
        }

        if (_channel != null)
        {
            Log.Information("StopAsync: markerar channel complete");
            _channel.Writer.TryComplete();
        }

        if (_sendTask != null)
        {
            try
            {
                Log.Information("StopAsync: väntar på send-loop att tömma buffert");
                await _sendTask;
                Log.Information("StopAsync: send-loop klar");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "System audio send loop failed to complete");
            }
        }

        if (sendEndRecording && _webSocketService != null && _webSocketService.IsOpen)
        {
            try
            {
                Log.Information("StopAsync: skickar end_recording efter sista chunk");
                await _webSocketService.SendEndRecordingCommandAsync();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "StopAsync: kunde inte skicka end_recording");
            }
        }

        Log.Information("StopAsync: cleanup start");
        Cleanup();
        Log.Information("StopAsync: cleanup klar");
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
                Log.Error(ex, "System audio capture loop failed");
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
                StreamId: 1,
                TimestampMs: timestampMs,
                Bytes: payload.Length,
                Frames: frames,
                SampleRate: _waveFormat.SampleRate,
                BitsPerSample: _waveFormat.BitsPerSample,
                Channels: _waveFormat.Channels,
                Encoding: _waveFormat.Encoding.ToString()));

            if (_formatSent)
            {
                EnqueueChunk(payload, metadata);
                continue;
            }

            _bufferedChunks.Add(new ChunkMessage(payload, metadata));
        }
    }

    private void InitializeSilenceRenderer()
    {
        if (_device == null || _waveFormat == null)
        {
            return;
        }

        try
        {
            _renderClient = _device.AudioClient;
            _renderClient.Initialize(
                AudioClientShareMode.Shared,
                AudioClientStreamFlags.None,
                10000000,
                0,
                _waveFormat,
                Guid.Empty);
            _renderAudio = _renderClient.AudioRenderClient;
            _renderClient.Start();

            _renderThread = new Thread(RenderSilenceLoop)
            {
                IsBackground = true,
                Name = "SystemAudioSilenceRenderLoop"
            };
            _renderThread.Start();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to initialize silence renderer");
        }
    }

    private void RenderSilenceLoop()
    {
        if (_renderClient == null || _renderAudio == null || _waveFormat == null)
        {
            return;
        }

        const int renderPollMs = 10;
        while (_cts != null && !_cts.IsCancellationRequested)
        {
            try
            {
                var padding = _renderClient.CurrentPadding;
                var bufferFrames = _renderClient.BufferSize;
                var framesAvailable = bufferFrames - padding;
                if (framesAvailable > 0)
                {
                    var renderBuffer = _renderAudio.GetBuffer(framesAvailable);
                    var bytes = framesAvailable * _waveFormat.BlockAlign;
                    var zeroBytes = new byte[bytes];
                    Marshal.Copy(zeroBytes, 0, renderBuffer, bytes);
                    _renderAudio.ReleaseBuffer(framesAvailable, AudioClientBufferFlags.None);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Silence render loop failed");
            }

            Thread.Sleep(renderPollMs);
        }
    }

    private void Cleanup()
    {
        _cts?.Cancel();

        _captureThread?.Join(TimeSpan.FromSeconds(2));
        _captureThread = null;

        _renderThread?.Join(TimeSpan.FromSeconds(2));
        _renderThread = null;

        _captureEvent?.Dispose();
        _captureEvent = null;

        _captureClient = null;

        if (_renderClient != null)
        {
            try
            {
                _renderClient.Stop();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to stop silence renderer");
            }
        }

        _renderAudio = null;

        _renderClient?.Dispose();
        _renderClient = null;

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
            Log.Error(ex, "Failed to send system audio format");
        }
    }

    private void EnqueueChunk(byte[] payload, string metadata)
    {
        var chunk = new ChunkMessage(payload, metadata);
        _channel?.Writer.TryWrite(chunk);
    }

}
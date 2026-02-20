using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using NAudio.Wave;
using Serilog;
using System.Buffers.Binary;
using System.Text.Json;
using System.Collections.Generic;

namespace maui_blazor_template.Services.RecordingServices;

public sealed class SystemAudioCapture
{
    private WasapiLoopbackCapture? _capture;
    private Channel<byte[]>? _channel;
    private Task? _sendTask;
    private CancellationTokenSource? _cts;
    private WebSocketService? _webSocketService;
    private long _startTimestamp;
    private double _timestampFactor;
    private bool _formatSent;
    private readonly List<byte[]> _bufferedChunks = new();

    public Task StartAsync(WebSocketService webSocketService)
    {
        if (_capture != null)
        {
            return Task.CompletedTask;
        }

        _webSocketService = webSocketService;
        _cts = new CancellationTokenSource();
        _channel = Channel.CreateUnbounded<byte[]>();
        _startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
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
                        await _webSocketService.SendBinaryAsync(chunk, _cts.Token);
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

        _capture = new WasapiLoopbackCapture();
        var format = _capture.WaveFormat;
        var formatJson = JsonSerializer.Serialize(new
        {
            stream = "system",
            sample_rate = format.SampleRate,
            bits_per_sample = format.BitsPerSample,
            channels = format.Channels,
            encoding = format.Encoding.ToString()
        });
        Log.Information("System audio format: {FormatJson}", formatJson);
        _ = SendFormatAsync(formatJson);
        _capture.DataAvailable += OnDataAvailable;
        _capture.RecordingStopped += OnRecordingStopped;
        _capture.StartRecording();

        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_capture == null)
        {
            return;
        }

        try
        {
            _capture.StopRecording();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to stop system audio capture");
        }

        if (_channel != null)
        {
            _channel.Writer.TryComplete();
        }

        if (_sendTask != null)
        {
            try
            {
                await _sendTask;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "System audio send loop failed to complete");
            }
        }

        Cleanup();
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_channel == null || e.BytesRecorded <= 0)
        {
            return;
        }

        var payload = new byte[e.BytesRecorded];
        Buffer.BlockCopy(e.Buffer, 0, payload, 0, e.BytesRecorded);

        var framed = new byte[1 + 8 + payload.Length];
        framed[0] = 1; // stream_id: 1 = system
        var ticks = System.Diagnostics.Stopwatch.GetTimestamp() - _startTimestamp;
        var timestampMs = (long)(ticks * _timestampFactor);
        BinaryPrimitives.WriteInt64LittleEndian(framed.AsSpan(1, 8), timestampMs);
        Buffer.BlockCopy(payload, 0, framed, 9, payload.Length);

        if (_formatSent)
        {
            _channel.Writer.TryWrite(framed);
            return;
        }

        _bufferedChunks.Add(framed);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception != null)
        {
            Log.Error(e.Exception, "System audio capture stopped with error");
        }
    }

    private void Cleanup()
    {
        if (_capture != null)
        {
            _capture.DataAvailable -= OnDataAvailable;
            _capture.RecordingStopped -= OnRecordingStopped;
            _capture.Dispose();
            _capture = null;
        }

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _channel = null;
        _sendTask = null;
        _webSocketService = null;
        _bufferedChunks.Clear();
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
}

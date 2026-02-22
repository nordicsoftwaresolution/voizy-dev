"""
FFmpeg utilities for system audio recordings.

Converts raw PCM files (captured over the recording WebSocket) to WAV/PCM.
Output files follow the same naming convention as the input, but with .wav.
"""

from __future__ import annotations

import json
import subprocess
from pathlib import Path
from typing import Dict, Any

from log_service import get_logger

logger = get_logger("ffmpeg_system_sound")


def _infer_sample_fmt(format_meta: dict) -> str:
    """Map client encoding/bits to an ffmpeg sample format string."""
    encoding = str(format_meta.get("encoding", "")).lower()
    bits = int(format_meta.get("bits_per_sample") or format_meta.get("BitsPerSample") or 16)

    if "float" in encoding:
        return "f32le" if bits >= 32 else "f16le"

    if bits >= 32:
        return "s32le"
    if bits >= 24:
        return "s24le"
    return "s16le"


def start_ffmpeg_stream(format_meta: dict, output_path: Path) -> subprocess.Popen:
    """Start an ffmpeg process that reads PCM from stdin."""
    sample_rate = int(format_meta.get("sample_rate") or format_meta.get("SampleRate") or 48000)
    channels = int(format_meta.get("channels") or format_meta.get("Channels") or 2)
    sample_fmt = _infer_sample_fmt(format_meta)
    output_path = Path(output_path)

    cmd = [
        "ffmpeg",
        "-y",
        "-f",
        sample_fmt,
        "-ar",
        str(sample_rate),
        "-ac",
        str(channels),
        "-i",
        "pipe:0",
        "-ar",
        "24000",
        "-ac",
        "1",
        "-c:a",
        "pcm_s16le",
        str(output_path.with_suffix(".wav")),
    ]

    logger.debug("Startar ffmpeg-konvertering (stream): %s", " ".join(cmd))
    return subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)


def probe_wav(wav_path: Path) -> Dict[str, Any]:
    """Return a simplified ffprobe summary for a WAV file."""
    wav_path = Path(wav_path)
    cmd = [
        "ffprobe",
        "-v",
        "error",
        "-show_format",
        "-show_streams",
        "-print_format",
        "json",
        str(wav_path),
    ]

    result = subprocess.run(cmd, capture_output=True, text=True)
    if result.returncode != 0:
        raise RuntimeError(f"ffprobe misslyckades med kod {result.returncode}")

    payload = json.loads(result.stdout or "{}")
    streams = payload.get("streams") or []
    audio_stream = next((s for s in streams if s.get("codec_type") == "audio"), {})
    fmt = payload.get("format") or {}
    size_bytes = int(fmt.get("size") or 0)
    duration_sec = float(fmt.get("duration") or 0)
    size_mb = size_bytes / (1024 * 1024)
    size_calculated_10_min = (size_mb * 600 / duration_sec) if duration_sec > 0 else 0.0
    return {
        "path": str(wav_path),
        "duration": fmt.get("duration"),
        "size_MB": f"{size_mb:.2f}",
        "size_calculated_10_minutes_MB": f"{size_calculated_10_min:.2f}",
        "bit_rate": fmt.get("bit_rate"),
        "format_name": fmt.get("format_name"),
        "codec_name": audio_stream.get("codec_name"),
        "sample_rate": audio_stream.get("sample_rate"),
        "channels": audio_stream.get("channels"),
    }

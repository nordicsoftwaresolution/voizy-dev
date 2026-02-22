"""
FFmpeg utilities for mixing system + mic WAV recordings.
"""

from __future__ import annotations

import json
import subprocess
from pathlib import Path
from typing import Dict, Any

from log_service import get_logger

logger = get_logger("ffmpeg_mix")


def mix_wav(system_wav: Path, mic_wav: Path, output_wav: Path) -> None:
    """Mix two WAV files into one WAV output."""
    system_wav = Path(system_wav)
    mic_wav = Path(mic_wav)
    output_wav = Path(output_wav)

    cmd = [
        "ffmpeg",
        "-y",
        "-i",
        str(system_wav),
        "-i",
        str(mic_wav),
        "-filter_complex",
        "amix=inputs=2:duration=longest,pan=mono|c0=0.5*c0+0.5*c1",
        "-ar",
        "24000",
        "-ac",
        "1",
        "-c:a",
        "pcm_s16le",
        str(output_wav),
    ]

    logger.info("Start ffmpeg mix")
    logger.debug("Startar ffmpeg-mix: %s", " ".join(cmd))
    result = subprocess.run(cmd, capture_output=True, text=True)

    if result.returncode != 0:
        logger.error("FFmpeg mix failed: %s", result.stderr)
        raise RuntimeError(f"ffmpeg mix misslyckades med kod {result.returncode}")

    logger.info("Done ffmpeg mix")


def mix_wav_to_ogg(input_wav: Path, output_ogg: Path) -> None:
    """Convert mixed WAV to OGG/Opus at 24kHz, 24k bitrate."""
    input_wav = Path(input_wav)
    output_ogg = Path(output_ogg)

    cmd = [
        "ffmpeg",
        "-y",
        "-i",
        str(input_wav),
        "-ar",
        "24000",
        "-ac",
        "1",
        "-c:a",
        "libopus",
        "-vbr",
        "off",
        "-b:a",
        "24k",
        str(output_ogg),
    ]

    logger.info("Start ffmpeg mix ogg")
    logger.debug("Startar ffmpeg-ogg: %s", " ".join(cmd))
    result = subprocess.run(cmd, capture_output=True, text=True)

    if result.returncode != 0:
        logger.error("FFmpeg ogg mix failed: %s", result.stderr)
        raise RuntimeError(f"ffmpeg ogg misslyckades med kod {result.returncode}")

    logger.info("Done ffmpeg mix ogg")


def _probe_audio(path: Path) -> Dict[str, Any]:
    """Return a simplified ffprobe summary for an audio file."""
    path = Path(path)
    cmd = [
        "ffprobe",
        "-v",
        "error",
        "-show_format",
        "-show_streams",
        "-print_format",
        "json",
        str(path),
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
        "path": str(path),
        "duration": fmt.get("duration"),
        "size_MB": f"{size_mb:.2f}",
        "size_calculated_10_minutes_MB": f"{size_calculated_10_min:.2f}",
        "bit_rate": fmt.get("bit_rate"),
        "format_name": fmt.get("format_name"),
        "codec_name": audio_stream.get("codec_name"),
        "sample_rate": audio_stream.get("sample_rate"),
        "channels": audio_stream.get("channels"),
    }


def probe_wav(wav_path: Path) -> Dict[str, Any]:
    return _probe_audio(wav_path)


def probe_ogg(ogg_path: Path) -> Dict[str, Any]:
    return _probe_audio(ogg_path)

from __future__ import annotations

import json
import subprocess
from dataclasses import dataclass
from pathlib import Path


def _to_ffmpeg_format(bits_per_sample: int, encoding: str) -> str:
    if encoding.lower() == "ieeefloat":
        if bits_per_sample == 32:
            return "f32le"
        if bits_per_sample == 64:
            return "f64le"
    if encoding.lower() == "pcm":
        if bits_per_sample == 16:
            return "s16le"
        if bits_per_sample == 24:
            return "s24le"
        if bits_per_sample == 32:
            return "s32le"
    raise ValueError(f"Unsupported PCM format: {encoding} {bits_per_sample}-bit")


@dataclass
class FfmpegAudioEncoder:
    ogg_path: Path
    process: subprocess.Popen[bytes]

    def write(self, data: bytes) -> None:
        if self.process.stdin:
            self.process.stdin.write(data)

    def close(self) -> None:
        if self.process.stdin:
            self.process.stdin.close()
        self.process.wait()


def start_system_ogg_encoder(format_json: str, pcm_path: Path) -> FfmpegAudioEncoder:
    metadata = json.loads(format_json)
    sample_rate = int(metadata["sample_rate"])
    channels = int(metadata["channels"])
    bits_per_sample = int(metadata["bits_per_sample"])
    encoding = str(metadata["encoding"])
    ffmpeg_format = _to_ffmpeg_format(bits_per_sample, encoding)

    ogg_path = pcm_path.with_suffix(".ogg")

    args = [
        "ffmpeg",
        "-f",
        ffmpeg_format,
        "-ar",
        str(sample_rate),
        "-ac",
        str(channels),
        "-i",
        "pipe:0",
        "-c:a",
        "libopus",
        str(ogg_path),
    ]
    process = subprocess.Popen(
        args,
        stdin=subprocess.PIPE,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.PIPE,
    )
    return FfmpegAudioEncoder(ogg_path=ogg_path, process=process)

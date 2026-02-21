from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime
from pathlib import Path

TMP_DIR = Path(__file__).resolve().parent / "tmp"


@dataclass
class SystemAudioWriter:
    pcm_path: Path
    json_path: Path
    _pcm_handle: object
    _json_handle: object

    def write_pcm(self, data: bytes) -> None:
        self._pcm_handle.write(data)

    def write_chunk_metadata(self, metadata: str) -> None:
        self._json_handle.write(metadata + "\n")

    def write_format(self, payload: str) -> None:
        self._json_handle.write(payload + "\n")

    def close(self) -> None:
        try:
            self._pcm_handle.flush()
            self._json_handle.flush()
        finally:
            self._pcm_handle.close()
            self._json_handle.close()


def create_system_audio_writer(session_id: str) -> SystemAudioWriter:
    TMP_DIR.mkdir(parents=True, exist_ok=True)
    timestamp = datetime.now().strftime("%H_%M_%S")
    safe_session = session_id or "unknown"
    pcm_path = TMP_DIR / f"system_audio_{timestamp}_{safe_session}.pcm"
    json_path = TMP_DIR / f"system_audio_{timestamp}_{safe_session}.json"

    counter = 1
    while pcm_path.exists() or json_path.exists():
        pcm_path = TMP_DIR / f"system_audio_{timestamp}_{safe_session}_{counter}.pcm"
        json_path = TMP_DIR / f"system_audio_{timestamp}_{safe_session}_{counter}.json"
        counter += 1

    pcm_handle = open(pcm_path, "wb")
    json_handle = open(json_path, "w", encoding="utf-8")
    return SystemAudioWriter(
        pcm_path=pcm_path,
        json_path=json_path,
        _pcm_handle=pcm_handle,
        _json_handle=json_handle,
    )


@dataclass
class MicAudioWriter:
    pcm_path: Path
    json_path: Path
    _pcm_handle: object
    _json_handle: object

    def write_pcm(self, data: bytes) -> None:
        self._pcm_handle.write(data)

    def write_chunk_metadata(self, metadata: str) -> None:
        self._json_handle.write(metadata + "\n")

    def write_format(self, payload: str) -> None:
        self._json_handle.write(payload + "\n")

    def close(self) -> None:
        try:
            self._pcm_handle.flush()
            self._json_handle.flush()
        finally:
            self._pcm_handle.close()
            self._json_handle.close()


def create_mic_audio_writer(session_id: str) -> MicAudioWriter:
    TMP_DIR.mkdir(parents=True, exist_ok=True)
    timestamp = datetime.now().strftime("%H_%M_%S")
    safe_session = session_id or "unknown"
    pcm_path = TMP_DIR / f"mic_audio_{timestamp}_{safe_session}.pcm"
    json_path = TMP_DIR / f"mic_audio_{timestamp}_{safe_session}.json"

    counter = 1
    while pcm_path.exists() or json_path.exists():
        pcm_path = TMP_DIR / f"mic_audio_{timestamp}_{safe_session}_{counter}.pcm"
        json_path = TMP_DIR / f"mic_audio_{timestamp}_{safe_session}_{counter}.json"
        counter += 1

    pcm_handle = open(pcm_path, "wb")
    json_handle = open(json_path, "w", encoding="utf-8")
    return MicAudioWriter(
        pcm_path=pcm_path,
        json_path=json_path,
        _pcm_handle=pcm_handle,
        _json_handle=json_handle,
    )

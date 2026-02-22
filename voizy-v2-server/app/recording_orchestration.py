"""Recording session orchestration: protocol parsing, validation, writer coordination."""

from __future__ import annotations

import json
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path
from typing import Dict, TYPE_CHECKING, Optional, Tuple

from log_service import get_logger
from ffmpeg_mic_sound import probe_wav as probe_mic_wav
from ffmpeg_mic_sound import start_ffmpeg_stream as start_mic_stream
from ffmpeg_system_sound import probe_wav as probe_system_wav
from ffmpeg_mix import mix_wav, mix_wav_to_ogg, probe_wav as probe_mix_wav, probe_ogg as probe_mix_ogg
from ffmpeg_system_sound import start_ffmpeg_stream as start_system_stream
from database.audio_upload import upload_audio
from database.insert import insert_recording
from ai.groq_whisper import transcribe_audio
from ai.open_ai_contact_cause import extract_contact_cause
from ai.open_ai_plan import extract_plan
from ai.open_ai_symptoms import extract_symptoms

if TYPE_CHECKING:
    from audio import MicAudioWriter, SystemAudioWriter

logger = get_logger("recording_orchestration")


def _duration_to_mm_ss(duration: str | float | None) -> Optional[str]:
    """Convert duration in seconds (string or float) to MM:SS format."""
    if duration is None:
        return None
    try:
        sec = float(duration)
        m = int(sec) // 60
        s = int(sec) % 60
        return f"{m:02d}:{s:02d}"
    except (ValueError, TypeError):
        return None


def parse_session_id(session_meta: str) -> str:
    """Extract session ID from session meta JSON."""
    try:
        return json.loads(session_meta).get("SessionId", "unknown")
    except Exception:
        return "unknown"


def parse_session_meta(session_meta: str) -> dict:
    """
    Parse session_meta JSON once at connection start.
    Returns dict with SessionId, UserDeviceId, UserName, etc. for use at insert time.
    """
    try:
        data = json.loads(session_meta)
        return {
            "session_id": data.get("SessionId"),
            "device_id": data.get("UserDeviceId"),
            "user_name": data.get("UserName") or data.get("user_name"),
            "user_uid": data.get("UserUid") or data.get("user_uid"),
            "recording_template": data.get("RecordingTemplate") or data.get("recording_template"),
            "recording_name": data.get("RecordingName") or data.get("recording_name") or "Namnge din inspelning",
        }
    except Exception:
        return {"session_id": None, "device_id": None, "user_name": None, "user_uid": None, "recording_template": None, "recording_name": "Namnge din inspelning"}


class RecordingSession:
    """Orchestrates protocol parsing, validation, and writing for a recording session."""

    def __init__(
        self,
        system_writer: "SystemAudioWriter",
        mic_writer: "MicAudioWriter",
        session_meta: Optional[dict] = None,
    ) -> None:
        self._writers: Dict[int, object] = {
            1: system_writer,
            2: mic_writer,
        }
        self._session_meta = session_meta or {}
        self._metadata_text: Optional[str] = None
        self._expected_bytes: int = 0
        self._pending_writer: Optional[object] = None
        self._ffmpeg_streams: Dict[int, object] = {}
        self._format_meta: Dict[int, dict] = {}

    def process_message(self, message: dict) -> bool:
        """
        Process one WebSocket message.
        Returns True to continue the session, False to stop.
        """
        msg_type = message.get("type")

        if msg_type == "websocket.disconnect":
            logger.info("Client Close Frame Received")
            return False

        if "text" in message:
            return self._handle_text(message["text"])

        if "bytes" in message:
            self._handle_bytes(message["bytes"])
            return True

        return True

    def _handle_text(self, metadata_text: str) -> bool:
        parsed = json.loads(metadata_text)
        if parsed.get("type") == "end_recording":
            logger.info("End recording message received")
            self._metadata_text = None
            self._expected_bytes = 0
            self._pending_writer = None
            return False

        if "stream" in parsed or "stream_id" in parsed:
            stream_id = parsed.get("stream_id")
            if stream_id is None:
                stream_name = parsed.get("stream")
                stream_id = 1 if stream_name == "system" else 2 if stream_name == "mic" else None
            if stream_id in self._writers:
                self._writers[stream_id].write_format(metadata_text)
                self._format_meta[stream_id] = parsed
                self._start_ffmpeg_stream(stream_id, parsed)
            return True

        return True

    def _parse_framed_chunk(self, chunk: bytes) -> Optional[Tuple[str, bytes]]:
        if len(chunk) < 12:
            logger.warning("Chunk frame too small (%d bytes)", len(chunk))
            return None

        if chunk[0:4] != b"VZ01":
            logger.warning("Unknown chunk frame magic: %s", chunk[0:4])
            return None

        meta_len = int.from_bytes(chunk[4:8], "little", signed=False)
        payload_len = int.from_bytes(chunk[8:12], "little", signed=False)
        expected_total = 12 + meta_len + payload_len

        if len(chunk) != expected_total:
            logger.warning(
                "Chunk frame length mismatch expected=%d actual=%d",
                expected_total,
                len(chunk),
            )
            return None

        meta_start = 12
        meta_end = meta_start + meta_len
        metadata_text = chunk[meta_start:meta_end].decode("utf-8", errors="replace")
        payload = chunk[meta_end:]
        return metadata_text, payload

    def _handle_bytes(self, chunk: bytes) -> None:
        parsed = self._parse_framed_chunk(chunk)
        if parsed is None:
            return

        metadata_text, payload = parsed
        try:
            meta_json = json.loads(metadata_text)
        except Exception:
            logger.warning("Failed to parse chunk metadata JSON: %s", metadata_text)
            return

        stream_id = meta_json.get("StreamId") or meta_json.get("stream_id")
        if stream_id not in self._writers:
            return

        expected_bytes = int(meta_json.get("Bytes") or meta_json.get("bytes") or 0)
        if expected_bytes and len(payload) != expected_bytes:
            logger.warning(
                "Chunk size mismatch client metadata=%s actual=%d",
                metadata_text,
                len(payload),
            )

        writer = self._writers.get(stream_id)
        if writer is not None:
            writer.write_chunk_metadata(metadata_text)
            writer.write_pcm(payload)
            self._write_ffmpeg_payload(stream_id, payload)

    def finalize(self) -> None:
        for stream_id, process in list(self._ffmpeg_streams.items()):
            try:
                if process.stdin:
                    process.stdin.close()
                process.wait()
                if stream_id == 1:
                    logger.info("Done ffmpeg system audio")
                elif stream_id == 2:
                    logger.info("Done ffmpeg mic audio")
            except Exception:
                logger.error("FFmpeg-konvertering (stream %s) misslyckades", stream_id, exc_info=True)
        self._ffmpeg_streams.clear()
        self._write_final_parameters()

    def _write_final_parameters(self) -> None:
        system_writer = self._writers.get(1)
        mic_writer = self._writers.get(2)
        if system_writer is None or mic_writer is None:
            return

        system_wav = Path(system_writer.pcm_path).with_suffix(".wav")
        mic_wav = Path(mic_writer.pcm_path).with_suffix(".wav")
        suffix = system_wav.stem
        if suffix.startswith("system_audio_"):
            suffix = suffix[len("system_audio_"):]
        final_path = system_wav.parent / f"final_parameters_{suffix}.json"
        mix_wav_path = system_wav.parent / f"mixed_audio_{suffix}.wav"
        mix_ogg_path = system_wav.parent / f"mixed_audio_{suffix}.ogg"

        try:
            mix_wav(system_wav, mic_wav, mix_wav_path)
            mix_wav_to_ogg(mix_wav_path, mix_ogg_path)
            signed_url = upload_audio(mix_ogg_path)
            mix_probe = probe_mix_wav(mix_wav_path)
            recording_length = _duration_to_mm_ss(mix_probe.get("duration"))
            transcription = None
            if signed_url:
                transcription = transcribe_audio(signed_url)
            if transcription:
                with ThreadPoolExecutor(max_workers=3) as executor:
                    futures = {
                        executor.submit(extract_contact_cause, transcription): "contact_cause",
                        executor.submit(extract_plan, transcription): "plan",
                        executor.submit(extract_symptoms, transcription): "symptoms",
                    }
                    contact_cause = None
                    patient_plan = None
                    patient_symptoms = None
                    for future in as_completed(futures):
                        name = futures[future]
                        try:
                            result = future.result()
                            if name == "contact_cause":
                                contact_cause = result
                            elif name == "plan":
                                patient_plan = result
                            else:
                                patient_symptoms = result
                        except Exception:
                            logger.error("OpenAI extraction failed (%s)", name, exc_info=True)
                    insert_recording(
                        raw_transcription=transcription,
                        contact_cause=contact_cause,
                        patient_symptoms=patient_symptoms,
                        patient_plan=patient_plan,
                        device_id=self._session_meta.get("device_id"),
                        call_handler=self._session_meta.get("user_name"),
                        user_id=self._session_meta.get("user_uid"),
                        recording_template=self._session_meta.get("recording_template"),
                        recording_name=self._session_meta.get("recording_name"),
                        recording_length=recording_length,
                    )
            payload = {
                "system": probe_system_wav(system_wav),
                "mic": probe_mic_wav(mic_wav),
                "mix": mix_probe,
                "mix_ogg": probe_mix_ogg(mix_ogg_path),
            }
            final_path.write_text(json.dumps(payload, indent=2), encoding="utf-8")
        except Exception:
            logger.error("Failed to write final parameters", exc_info=True)

    def _start_ffmpeg_stream(self, stream_id: int, format_meta: dict) -> None:
        if stream_id in self._ffmpeg_streams:
            return
        writer = self._writers.get(stream_id)
        if writer is None:
            return
        output_path = writer.pcm_path.with_suffix(".ogg")
        try:
            if stream_id == 1:
                process = start_system_stream(format_meta, output_path)
            else:
                process = start_mic_stream(format_meta, output_path)
            self._ffmpeg_streams[stream_id] = process
        except Exception:
            logger.error("FFmpeg stream start failed (stream %s)", stream_id, exc_info=True)

    def _write_ffmpeg_payload(self, stream_id: int, payload: bytes) -> None:
        process = self._ffmpeg_streams.get(stream_id)
        if process is None or process.stdin is None:
            return
        try:
            process.stdin.write(payload)
            process.stdin.flush()
        except Exception:
            logger.error("FFmpeg stream write failed (stream %s)", stream_id, exc_info=True)


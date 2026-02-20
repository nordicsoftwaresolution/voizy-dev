# FIle handles routing for websocket and calls services

from fastapi import APIRouter, WebSocket, WebSocketDisconnect

import json

from audio import create_system_audio_writer
from ffmpeg_system_audio import start_system_ogg_encoder
from log_service import get_logger

router = APIRouter()
logger = get_logger("ws_recording")


@router.websocket("/ws/recording")
async def ws_recording(websocket: WebSocket) -> None:
    await websocket.accept()
    logger.info("WebSocket recording connected")
    session_meta = await websocket.receive_text()
    logger.info("WebSocket session meta: %s", session_meta)
    try:
        session_id = json.loads(session_meta).get("SessionId", "unknown")
    except Exception:
        session_id = "unknown"
    writer = create_system_audio_writer(session_id)
    format_meta = await websocket.receive_text()
    writer.write_format(format_meta)
    encoder = start_system_ogg_encoder(format_meta, writer.pcm_path)

    try:
        while True:
            message = await websocket.receive()
            payload = message.get("bytes")
            if payload and len(payload) > 9:
                stream_id = payload[0]
                if stream_id != 1:
                    continue
                timestamp_ms = int.from_bytes(payload[1:9], byteorder="little", signed=True)
                writer.write_header(stream_id, timestamp_ms, len(payload) - 9)
                pcm_chunk = payload[9:]
                writer.write_pcm(pcm_chunk)
                encoder.write(pcm_chunk)
    except WebSocketDisconnect:
        logger.info("WebSocket recording closed (client)")
        return
    except RuntimeError as exc:
        if "disconnect message has been received" in str(exc):
            logger.info("WebSocket recording closed (client)")
            return
        logger.error("WebSocket recording error", exc_info=exc)
    except Exception as exc:
        logger.error("WebSocket recording error", exc_info=exc)
    finally:
        try:
            writer.close()
            encoder.close()
            if encoder.process.returncode != 0 and encoder.process.stderr:
                error_output = encoder.process.stderr.read().decode("utf-8", errors="ignore")
                if error_output.strip():
                    logger.error("FFmpeg failed: %s", error_output)
            if websocket.client_state.name == "CONNECTED":
                await websocket.close()
                logger.info("WebSocket recording closed")
        except Exception:
            logger.error("WebSocket recording close failed", exc_info=True)

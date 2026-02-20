# FIle handles routing for websocket and calls services

from fastapi import APIRouter, WebSocket, WebSocketDisconnect

import json

from audio import create_system_audio_writer
from log_service import get_logger

router = APIRouter()
logger = get_logger("ws_recording")


@router.websocket("/ws/recording")
async def ws_recording(websocket: WebSocket) -> None:
    await websocket.accept()
    logger.info("WebSocket recording connected")
    session_meta = await websocket.receive_text()
    logger.info("WebSocket session meta: %s", session_meta)
    logger.info("WebSocket waiting for format meta")
    try:
        session_id = json.loads(session_meta).get("SessionId", "unknown")
    except Exception:
        session_id = "unknown"
    writer = create_system_audio_writer(session_id)
    format_meta = await websocket.receive_text()
    logger.info("WebSocket format meta: %s", format_meta)
    writer.write_format(format_meta)
    metadata_text = None
    expected_bytes = 0
    try:
        while True:
            message = await websocket.receive()
            msg_type = message.get("type")

            if msg_type == "websocket.disconnect":
                break

            if "text" in message:
                metadata_text = message["text"]
                parsed = json.loads(metadata_text)
                stream_id = parsed.get("StreamId") or parsed.get("stream_id")
                if stream_id != 1:
                    metadata_text = None
                    continue

                expected_bytes = int(parsed.get("Bytes") or parsed.get("bytes") or 0)
                continue

            if "bytes" in message and metadata_text:
                chunk = message["bytes"]
                if expected_bytes and len(chunk) != expected_bytes:
                    logger.warning(
                        "Chunk size mismatch client metadata=%s actual=%d",
                        metadata_text,
                        len(chunk),
                    )

                writer.write_chunk_metadata(metadata_text)
                writer.write_pcm(chunk)
                metadata_text = None
                expected_bytes = 0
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
            logger.info("WebSocket closing: flushing writer")
            writer.close()
            if websocket.client_state.name == "CONNECTED":
                await websocket.close()
                logger.info("WebSocket recording closed")
        except Exception:
            logger.error("WebSocket recording close failed", exc_info=True)

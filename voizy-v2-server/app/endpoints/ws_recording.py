# File handles WebSocket routing and delegates to services

from fastapi import APIRouter, WebSocket, WebSocketDisconnect

from audio import create_mic_audio_writer, create_system_audio_writer
from log_service import get_logger
from recording_orchestration import RecordingSession, parse_session_id, parse_session_meta

router = APIRouter()
logger = get_logger("ws_recording")


@router.websocket("/ws/recording")
async def ws_recording(websocket: WebSocket) -> None:
    await websocket.accept()
    logger.info("---------------------------------->WebSocket recording connected<----------------------------------")

    session_meta = await websocket.receive_text()
    logger.info("WebSocket session meta: %s", session_meta)

    session_id = parse_session_id(session_meta)
    parsed_meta = parse_session_meta(session_meta)
    system_writer = create_system_audio_writer(session_id)
    mic_writer = create_mic_audio_writer(session_id)

    session = RecordingSession(system_writer, mic_writer, session_meta=parsed_meta)

    try:
        while True:
            message = await websocket.receive()
            if not session.process_message(message):
                break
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
            logger.info("Flushing writer object")
            system_writer.close()
            mic_writer.close()
            logger.info("Waiting for ffmpeg conversion (streaming)")
            session.finalize()
            if websocket.client_state.name == "CONNECTED":
                logger.info("Server Close Frame Sent")
                await websocket.close()
                logger.info("---------------------------------->WebSocket recording closed<----------------------------------")
            else:
                logger.info(
                    "WebSocket befann sig i state %s när close-frame skulle skickas",
                    websocket.client_state.name,
                )
        except Exception:
            logger.error("WebSocket recording close failed", exc_info=True)

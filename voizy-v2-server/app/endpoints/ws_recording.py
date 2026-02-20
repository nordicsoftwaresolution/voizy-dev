from fastapi import APIRouter, WebSocket, WebSocketDisconnect

from log_service import get_logger

router = APIRouter()
logger = get_logger("ws_recording")


@router.websocket("/ws/recording")
async def ws_recording(websocket: WebSocket) -> None:
    await websocket.accept()
    logger.info("WebSocket recording connected")

    try:
        while True:
            await websocket.receive()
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
            if websocket.client_state.name == "CONNECTED":
                await websocket.close()
                logger.info("WebSocket recording closed")
        except Exception:
            logger.error("WebSocket recording close failed", exc_info=True)

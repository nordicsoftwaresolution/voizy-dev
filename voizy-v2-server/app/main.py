from pathlib import Path

from dotenv import load_dotenv
from fastapi import FastAPI

from endpoints.ws_recording import router as ws_recording_router

load_dotenv(Path(__file__).resolve().parent / ".env")

app = FastAPI()
app.include_router(ws_recording_router)

@app.get("/health")
def health():
    return {"ok": True}

@app.get("/test")
def test():
    return {"msg": "hello from api"}

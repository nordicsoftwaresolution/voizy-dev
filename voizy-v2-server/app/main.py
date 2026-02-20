from fastapi import FastAPI

from endpoints.ws_recording import router as ws_recording_router

app = FastAPI()
app.include_router(ws_recording_router)

@app.get("/health")
def health():
    return {"ok": True}

@app.get("/test")
def test():
    return {"msg": "hello from api"}

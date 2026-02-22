"""
Groq Whisper transcription for Voizy audio.
Transcribes audio using Groq's Whisper API via signed URL.
"""

from __future__ import annotations

import os
from typing import Optional

import requests

from log_service import get_logger

logger = get_logger("groq_whisper")

BASE_URL = "https://api.groq.com/openai/v1/audio/transcriptions"


def transcribe_audio(signed_url: str) -> Optional[str]:
    """
    Transcribe audio from signed URL using Groq Whisper API.

    Args:
        signed_url: Signed URL to the OGG audio file.

    Returns:
        Transcribed text or None if failed.
    """
    api_key = os.environ.get("GROQ_KEY")
    if not api_key:
        logger.error("Groq transcription failed: GROQ_KEY not set in .env")
        return None

    if not signed_url:
        logger.error("Groq transcription failed: no signed URL provided")
        return None

    try:
        logger.info("Start Groq")

        data = {
            "model": "whisper-large-v3",
            "response_format": "text",
            "language": "sv",
        }
        headers = {
            "Authorization": f"Bearer {api_key}",
        }
        files = {
            "url": (None, signed_url),
        }

        response = requests.post(
            BASE_URL,
            files=files,
            data=data,
            headers=headers,
            timeout=300,
        )

        if response.status_code == 200:
            transcription = response.text.strip()
            logger.info("Done Groq %s", transcription)
            return transcription

        logger.error(
            "Groq API error: %s - %s",
            response.status_code,
            response.text,
        )
        return None

    except requests.exceptions.Timeout:
        logger.error("Groq API request timed out after 300 seconds")
        return None
    except requests.exceptions.RequestException as exc:
        logger.error("Groq API request failed: %s", exc)
        return None
    except Exception as exc:
        logger.error("Groq transcription error: %s", exc, exc_info=True)
        return None

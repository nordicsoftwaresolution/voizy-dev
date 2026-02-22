"""
Upload mixed audio to Supabase Storage and return a signed URL.
"""

from __future__ import annotations

import json
import os
from pathlib import Path
from typing import Optional
from uuid import uuid4

import requests

from log_service import get_logger

logger = get_logger("audio_upload")

SUPABASE_URL = "https://lnhuysuwswvfjbyyfcmi.supabase.co"
BUCKET_NAME = "voizy-go-audio"


def upload_audio(file_path: Path | str) -> Optional[str]:
    """
    Upload audio file to Supabase Storage and return signed URL.
    Uses SUPABASE_SECRET from environment.
    """
    path = Path(file_path)
    if not path.exists():
        logger.error("Supabase upload failed: file missing: %s", path)
        return None

    supabase_secret = os.environ.get("SUPABASE_SECRET")
    if not supabase_secret:
        logger.error("Supabase upload failed: SUPABASE_SECRET not set in .env")
        return None

    try:
        logger.info("Start Supabase upload")

        object_key = f"{uuid4()}_{path.name}"
        upload_url = f"{SUPABASE_URL}/storage/v1/object/{BUCKET_NAME}/{object_key}"

        with open(path, "rb") as audio_file:
            headers = {
                "Authorization": f"Bearer {supabase_secret}",
                "x-upsert": "true",
                "Content-Type": "audio/ogg",
            }
            upload_response = requests.post(
                upload_url, headers=headers, data=audio_file, timeout=300
            )

        if upload_response.status_code >= 400:
            logger.error(
                "Supabase upload failed: %s - %s",
                upload_response.status_code,
                upload_response.text,
            )
            return None

        signed_url_request = (
            f"{SUPABASE_URL}/storage/v1/object/sign/{BUCKET_NAME}/{object_key}"
        )
        signed_url_body = json.dumps({"expiresIn": 300})
        signed_url_headers = {
            "Authorization": f"Bearer {supabase_secret}",
            "Content-Type": "application/json",
        }
        signed_url_response = requests.post(
            signed_url_request,
            headers=signed_url_headers,
            data=signed_url_body,
            timeout=60,
        )

        if signed_url_response.status_code >= 400:
            logger.error(
                "Supabase signed URL failed: %s - %s",
                signed_url_response.status_code,
                signed_url_response.text,
            )
            return None

        response_json = signed_url_response.json()
        signed_url = response_json.get("signedURL")
        if not signed_url:
            logger.error("Supabase signed URL missing in response")
            return None

        if signed_url.startswith("http"):
            full_signed_url = signed_url.replace(
                "/object/sign/", "/storage/v1/object/sign/"
            )
        else:
            full_signed_url = f"{SUPABASE_URL}{signed_url.replace('/object/sign/', '/storage/v1/object/sign/')}"

        logger.info("Done supabase upload %s", full_signed_url)
        return full_signed_url

    except requests.RequestException as exc:
        logger.error("Supabase upload request failed: %s", exc)
        return None
    except Exception as exc:
        logger.error("Supabase upload error: %s", exc, exc_info=True)
        return None

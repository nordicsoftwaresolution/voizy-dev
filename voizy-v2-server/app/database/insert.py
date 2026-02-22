"""
Database insertion for Voizy recordings using Supabase.
Inserts recording data via insert_saved_recordings RPC.
"""

from __future__ import annotations

import os
from datetime import datetime, timezone
from typing import Optional

from log_service import get_logger
from supabase import create_client

logger = get_logger("database_insert")

SUPABASE_URL = "https://lnhuysuwswvfjbyyfcmi.supabase.co"


def insert_recording(
    raw_transcription: str,
    contact_cause: Optional[str],
    patient_symptoms: Optional[str],
    patient_plan: Optional[str],
    device_id: Optional[str] = None,
    call_handler: Optional[str] = None,
    user_id: Optional[str] = None,
    recording_template: Optional[str] = None,
    recording_name: Optional[str] = None,
    recording_length: Optional[str] = None,
) -> bool:
    """
    Insert recording data into Supabase via insert_saved_recordings RPC.

    Args:
        raw_transcription: Full transcription from Groq
        contact_cause: Extracted contact cause from OpenAI
        patient_symptoms: Extracted symptoms from OpenAI
        patient_plan: Extracted plan from OpenAI
        device_id: UserDeviceId from session_meta (parsed at connection start)
        call_handler: UserName from session_meta (parsed at connection start)
        user_id: UserUid from session_meta (parsed at connection start)
        recording_template: Recording template from session_meta (parsed at connection start)
        recording_name: Recording name from session_meta, or placeholder if empty

    Returns:
        True if insertion successful, False otherwise
    """
    supabase_secret = os.environ.get("SUPABASE_SECRET")
    if not supabase_secret:
        logger.error("Database insert failed: SUPABASE_SECRET not set in .env")
        return False

    try:
        logger.info("Start database insert")

        supabase = create_client(SUPABASE_URL, supabase_secret)
        current_timestamp = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%fZ")

        response = supabase.rpc(
            "insert_saved_recordings",
            {
                "p_raw_transcription": raw_transcription,
                "p_contact_cause": contact_cause,
                "p_patient_symptoms": patient_symptoms,
                "p_patient_plan": patient_plan,
                "p_recording_lenght": recording_length,
                "p_recording_name": recording_name,
                "p_recording_template": recording_template,
                "p_date_time": current_timestamp,
                "p_user_id": user_id,
                "p_device_id": device_id,
                "p_call_handler": call_handler,
            },
        ).execute()

        if response.data is not None:
            logger.info("Done database insert")
            return True

        logger.error("Database insert returned no data")
        return False

    except Exception as exc:
        logger.error("Database insert failed: %s", exc, exc_info=True)
        return False

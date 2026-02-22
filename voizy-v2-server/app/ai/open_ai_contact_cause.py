"""
OpenAI Contact Cause Extraction for Voizy.
Extracts the reason for patient contact from transcription.
"""

from __future__ import annotations

import os
from typing import Optional

from log_service import get_logger
from openai import OpenAI

logger = get_logger("open_ai_contact_cause")

SYSTEM_PROMPT = """Din uppgift är att extrahera anledningen till att en patient har ringt till vårdcentralen från ett samtal mellan sjuksköterska och patient.
-Lista inte alla symptom som patienten och sjuksköterska diskuterar. Det du svarar ska användas som rubrik till en patient journalanteckning.
-Formulera alltid svaret i substantiverade form.
-Svara alltid med patientens anledning till varför patienten ringer, inte symptom som framkommer under samtalet.
-Svara alltid med endast anledning till att patienten ringt.
-Svara alltid utan specialtecken och radbyte.
-Svara alltid punkt och stor bokstav."""


def extract_contact_cause(transcription_text: str) -> Optional[str]:
    """
    Extract contact cause from transcription using OpenAI.

    Returns:
        Extracted contact cause or None if failed.
    """
    api_key = os.environ.get("OPENAI_KEY")
    if not api_key:
        logger.error("Contact cause failed: OPENAI_KEY not set in .env")
        return None

    if not transcription_text or not transcription_text.strip():
        logger.warning("Contact cause: empty transcription text provided")
        return None

    try:
        logger.info("Start Contact Cause")

        client = OpenAI(api_key=api_key)
        response = client.chat.completions.create(
            model="gpt-4o-mini",
            messages=[
                {"role": "system", "content": SYSTEM_PROMPT},
                {"role": "user", "content": transcription_text},
            ],
            max_tokens=200,
            temperature=0.1,
        )

        result = response.choices[0].message.content.strip()
        logger.info("Done Contact Cause %s", result)
        return result

    except Exception as exc:
        logger.error("Contact cause extraction failed: %s", exc, exc_info=True)
        return None

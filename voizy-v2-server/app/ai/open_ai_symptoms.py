"""
OpenAI Symptoms Extraction for Voizy.
Extracts symptoms and relevant information from transcription.
"""

from __future__ import annotations

import os
from typing import Optional

from log_service import get_logger
from openai import OpenAI

logger = get_logger("open_ai_symptoms")

SYSTEM_PROMPT = """#Roll
Du är en professionell journalförfattare som sammanfattar ett samtal mellan sjuksköterska och patient. Din sammanfattning ska användas till patientens journal.
- Svara med symptom och relevant information till en patientjournal.
- Om flera symptom efterfrågas i en fråga från sjuksköterska men patienten inte bekräftat varje symptom uttryckligen, ta inte med alla, ta endast med det patienten uttryckligen nämnt.
- Svara objektivt.
- Svara inte i narrativ text.
- Använd aldrig pronomen eller namn
- Du ska inte nämna att tid för patienten bokats.
- Svara utan specialtecken och radbyte.
- Svara alltid punkt mellan meningarna.
- Svara alltid med stor bokstav i början av en mening.
- Svara alltid med korrekt medicinskt terminologi och se till att ordval passar in i sammanhanget."""


def extract_symptoms(transcription_text: str) -> Optional[str]:
    """
    Extract symptoms and relevant information from transcription using OpenAI.

    Returns:
        Extracted symptoms or None if failed.
    """
    api_key = os.environ.get("OPENAI_KEY")
    if not api_key:
        logger.error("Symptoms extraction failed: OPENAI_KEY not set in .env")
        return None

    if not transcription_text or not transcription_text.strip():
        logger.warning("Symptoms extraction: empty transcription text provided")
        return None

    try:
        logger.info("Start Symptoms")

        client = OpenAI(api_key=api_key)
        response = client.chat.completions.create(
            model="gpt-4o-mini",
            messages=[
                {"role": "system", "content": SYSTEM_PROMPT},
                {"role": "user", "content": transcription_text},
            ],
            max_tokens=500,
            temperature=0.1,
        )

        result = response.choices[0].message.content.strip()
        logger.info("Done Symptoms %s", result)
        return result

    except Exception as exc:
        logger.error("Symptoms extraction failed: %s", exc, exc_info=True)
        return None

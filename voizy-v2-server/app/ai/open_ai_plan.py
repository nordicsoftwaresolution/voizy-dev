"""
OpenAI Plan Extraction for Voizy.
Extracts agreed actions/decisions from transcription.
"""

from __future__ import annotations

import os
from typing import Optional

from log_service import get_logger
from openai import OpenAI

logger = get_logger("open_ai_plan")

SYSTEM_PROMPT = """#Roll
- Din uppgift är att extrahera vad patient och sjuksköterska kommit fram till för överenskommen åtgärd för patienten under samtalet.
- Om tid bokas i samtal svara alltid så att tidpunkter återges exakt såsom de nämns i samtalet, inklusive om det gäller idag, imorgon eller annan specifik dag.
- Använd aldrig pronomen eller namn.
- Svara alltid med överenskommen åtgärd i kort objektiv form och ej narrativ text.
- Svara alltid utan specialtecken och radbyte.
- Svara alltid punkt och stor bokstav i början av mening."""


def extract_plan(transcription_text: str) -> Optional[str]:
    """
    Extract plan/agreed actions from transcription using OpenAI.

    Returns:
        Extracted plan or None if failed.
    """
    api_key = os.environ.get("OPENAI_KEY")
    if not api_key:
        logger.error("Plan extraction failed: OPENAI_KEY not set in .env")
        return None

    if not transcription_text or not transcription_text.strip():
        logger.warning("Plan extraction: empty transcription text provided")
        return None

    try:
        logger.info("Start Plan")

        client = OpenAI(api_key=api_key)
        response = client.chat.completions.create(
            model="gpt-4o-mini",
            messages=[
                {"role": "system", "content": SYSTEM_PROMPT},
                {"role": "user", "content": transcription_text},
            ],
            max_tokens=300,
            temperature=0.1,
        )

        result = response.choices[0].message.content.strip()
        logger.info("Done Plan %s", result)
        return result

    except Exception as exc:
        logger.error("Plan extraction failed: %s", exc, exc_info=True)
        return None

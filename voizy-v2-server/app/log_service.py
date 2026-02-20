from __future__ import annotations

import logging
from datetime import datetime
from pathlib import Path

LOG_DIR = Path(__file__).resolve().parent / "tmp"

class PrefixExceptionFormatter(logging.Formatter):
    def format(self, record: logging.LogRecord) -> str:
        header = super().format(record)

        if not record.exc_info:
            return header

        exc_text = self.formatException(record.exc_info)
        prefixed = "\n".join(f"{header} | {line}" for line in exc_text.splitlines())
        return f"{header}\n{prefixed}"


def get_logger(name: str = "voizy") -> logging.Logger:
    LOG_DIR.mkdir(parents=True, exist_ok=True)
    log_file = LOG_DIR / f"log_{datetime.now().strftime('%d_%m_%Y')}.log"

    logger = logging.getLogger(name)
    logger.setLevel(logging.INFO)
    logger.propagate = False

    if not logger.handlers:
        handler = logging.FileHandler(log_file, encoding="utf-8")
        formatter = PrefixExceptionFormatter(
            "%(asctime)s | %(levelname)s | %(name)s | %(message)s",
            datefmt="%Y-%m-%d %H:%M:%S",
        )
        handler.setFormatter(formatter)
        logger.addHandler(handler)

    return logger

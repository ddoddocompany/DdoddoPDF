"""Gemini REST client; request text is kept only in memory."""
from __future__ import annotations

import json
import os
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen


RESULT_SCHEMA = {
    "type": "OBJECT", "properties": {
        "title": {"type": "STRING"}, "tldr": {"type": "ARRAY", "items": {"type": "STRING"}},
        "bullets": {"type": "ARRAY", "items": {"type": "OBJECT", "properties": {
            "text": {"type": "STRING"}, "page": {"type": "INTEGER"}, "quote": {"type": "STRING"}}, "required": ["text", "page", "quote"]}},
        "risks": {"type": "ARRAY", "items": {"type": "OBJECT", "properties": {
            "level": {"type": "STRING", "enum": ["high", "medium", "info"]}, "title": {"type": "STRING"},
            "detail": {"type": "STRING"}, "page": {"type": "INTEGER"}, "quote": {"type": "STRING"}},
            "required": ["level", "title", "detail", "page", "quote"]}},
        "answer": {"type": "STRING"}, "citations": {"type": "ARRAY", "items": {"type": "OBJECT", "properties": {
            "page": {"type": "INTEGER"}, "quote": {"type": "STRING"}}, "required": ["page", "quote"]}},
    }, "required": ["title", "tldr", "bullets", "risks", "answer", "citations"]
}


class GeminiError(Exception):
    pass


class GeminiClient:
    def __init__(self, api_key: str | None = None, model: str | None = None,
                 large_model: str | None = None, timeout: int = 60):
        self.api_key = api_key if api_key is not None else os.environ.get("GEMINI_API_KEY", "")
        self.model = model or os.environ.get("GEMINI_MODEL", "gemini-3.8-flash")
        self.large_model = large_model or os.environ.get("GEMINI_LARGE_MODEL", "gemini-3.5-flash-lite")
        self.timeout = timeout

    def summarize(self, mode: str, pages_text: str, question: str = "", language: str = "ko") -> dict:
        if not self.api_key:
            raise GeminiError("AI service is not configured")
        mode_instructions = {
            "summary": "Summarize the document faithfully. Every bullet, risk, and citation must be grounded in a page.",
            "contract": "Review contract risks, especially auto-renewal, penalties, liability limits, unilateral termination, and ownership of personal data or intellectual property. Assign high to material immediate or one-sided exposure, medium to meaningful but limited exposure, and info to noteworthy neutral terms.",
            "qa": "Answer only from the document. If the document does not support an answer, say in Korean '문서에서 확인되지 않습니다' (or the equivalent in the requested language); do not guess.",
        }.get(mode, "Follow the requested mode using only the document.")
        prompt = (f"Return only JSON matching the schema. Language: {language}. Mode: {mode}.\n"
                  f"{mode_instructions}\n"
                  "The document uses exact page markers in the form [PAGE N]. Cite only the exact 1-based N shown by the marker. "
                  "Every bullets, risks, and citations item must include that page number and a quote copied verbatim from the page text. "
                  "Each quote must be 15-40 characters and must match the supplied text exactly; never invent or normalize a quote. "
                  "When no supporting passage exists, omit the item instead of fabricating evidence.\n"
                  f"Question: {question}\nDocument pages follow:\n{pages_text}")
        body = json.dumps({"contents": [{"parts": [{"text": prompt}]}], "generationConfig": {
            "responseMimeType": "application/json", "responseSchema": RESULT_SCHEMA}}, ensure_ascii=False).encode()
        selected_model = self.large_model if len(pages_text) > 100_000 else self.model
        request = Request(f"https://generativelanguage.googleapis.com/v1beta/models/{selected_model}:generateContent",
                          data=body, headers={"Content-Type": "application/json", "x-goog-api-key": self.api_key}, method="POST")
        try:
            with urlopen(request, timeout=self.timeout) as response:
                result = json.loads(response.read())
            text = result["candidates"][0]["content"]["parts"][0]["text"]
            parsed = json.loads(text)
            if not isinstance(parsed, dict):
                raise ValueError("not an object")
            return parsed
        except (HTTPError, URLError, TimeoutError, OSError, KeyError, IndexError, TypeError, ValueError) as exc:
            raise GeminiError("AI service request failed") from exc


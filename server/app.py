"""Small standard-library HTTP API for DdoddoPDF Pro."""
from __future__ import annotations

import json
import smtplib
import os
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from email.message import EmailMessage
from pathlib import Path
from typing import Any
from urllib.parse import urlsplit

from db import Database, reset_at
from gemini_proxy import GeminiClient
from paddle_webhook import handle_event, verify_signature


SERVICE = "ddoddopdf-pro"
VERSION = "1.0.0"


class ProApplication:
    def __init__(self, db: Database, gemini: Any | None = None, webhook_secret: str | None = None,
                 credits_limit: int | None = None, devices_limit: int | None = None,
                 rate_limit: int | None = None, max_pages_chars: int = 400_000,
                 license_email_sender=None):
        self.db = db
        self.gemini = gemini or GeminiClient()
        self.webhook_secret = webhook_secret if webhook_secret is not None else os.environ.get("PADDLE_WEBHOOK_SECRET", "")
        self.credits_limit = credits_limit if credits_limit is not None else int(os.environ.get("PRO_MONTHLY_CREDITS", "300"))
        self.devices_limit = devices_limit if devices_limit is not None else int(os.environ.get("MAX_DEVICES_PER_LICENSE", "3"))
        self.rate_limit = rate_limit if rate_limit is not None else int(os.environ.get("AI_RATE_LIMIT_PER_MINUTE", "10"))
        self.max_pages_chars = max_pages_chars
        self.license_email_sender = license_email_sender
        self._rates: dict[str, list[float]] = {}
        self._rate_lock = threading.Lock()

    def notify_license(self, email: str, license_key: str, plan: str) -> None:
        sender = self.license_email_sender or _smtp_license_sender
        if self.license_email_sender is None and not all(os.environ.get(name) for name in
                ("SMTP_HOST", "SMTP_PORT", "SMTP_USER", "SMTP_PASS", "SMTP_FROM")):
            return
        threading.Thread(target=_safe_send_license, args=(sender, email, license_key, plan), daemon=True).start()

    def check_rate(self, key: str, now: float | None = None) -> bool:
        current = now if now is not None else time.monotonic()
        with self._rate_lock:
            attempts = [value for value in self._rates.get(key, []) if current - value < 60]
            if len(attempts) >= self.rate_limit:
                self._rates[key] = attempts
                return False
            attempts.append(current)
            self._rates[key] = attempts
            return True

    def license_status(self, key: str) -> tuple[int, dict[str, Any]]:
        license_row = self.db.get_license(key)
        if not license_row:
            return 403, {"error": "invalid_license"}
        if license_row["status"] not in ("active", "trialing"):
            return 403, {"error": "license_inactive"}
        used = self.db.credits_used(key)
        return 200, {"ok": True, "plan": license_row["plan"], "status": license_row["status"],
                     "credits_used": used, "credits_limit": self.credits_limit,
                     "reset_at": reset_at(), "devices_active": self.db.device_count(key),
                     "devices_limit": self.devices_limit}


def make_handler(app: ProApplication):
    class Handler(BaseHTTPRequestHandler):
        server_version = "DdoddoPDFPro/1.0"

        def log_message(self, fmt: str, *args: Any) -> None:
            # Do not emit request bodies, license keys, or document text.
            return

        def _send(self, status: int, body: dict[str, Any]) -> None:
            raw = json.dumps(body, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(raw)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(raw)

        def _payload_too_large(self) -> None:
            self.close_connection = True
            raw = json.dumps({"error": "payload_too_large",
                              "message": "문서가 너무 큽니다. 쪽 범위를 나누어 요청해 주세요."},
                             ensure_ascii=False, separators=(",", ":")).encode("utf-8")
            self.send_response(413)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(raw)))
            self.send_header("Connection", "close")
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(raw)
            self.wfile.flush()

        def _body(self, maximum: int = 1_000_000) -> dict[str, Any] | None:
            try:
                size = int(self.headers.get("Content-Length", "0"))
                if size < 0 or size > maximum:
                    self._payload_too_large()
                    return None
                raw = self.rfile.read(size)
                parsed = json.loads(raw.decode("utf-8"))
                if not isinstance(parsed, dict):
                    raise ValueError("object required")
                return parsed
            except (ValueError, UnicodeDecodeError, json.JSONDecodeError):
                self._send(400, {"error": "invalid_json"})
                return None

        def _credentials(self) -> tuple[str, str] | None:
            key = self.headers.get("X-License-Key", "").strip()
            device_id = self.headers.get("X-Device-Id", "").strip()
            if not key or not device_id:
                self._send(401, {"error": "authentication_required"})
                return None
            license_row = app.db.get_license(key)
            if not license_row:
                self._send(403, {"error": "invalid_license"})
                return None
            if license_row["status"] not in ("active", "trialing"):
                self._send(403, {"error": "license_inactive"})
                return None
            if not app.db.has_device(key, device_id):
                self._send(403, {"error": "device_not_activated"})
                return None
            return key, device_id

        def do_GET(self) -> None:
            path = urlsplit(self.path).path
            if path == "/health":
                self._send(200, {"ok": True, "service": SERVICE, "version": VERSION})
                return
            if path == "/api/v1/license/status":
                creds = self._credentials()
                if creds:
                    status, result = app.license_status(creds[0])
                    self._send(status, result)
                return
            self._send(404, {"error": "not_found"})

        def do_POST(self) -> None:
            path = urlsplit(self.path).path
            if path == "/webhooks/paddle":
                if not app.webhook_secret:
                    self._send(503, {"error": "webhook_not_configured"})
                    return
                try:
                    size = int(self.headers.get("Content-Length", "0"))
                    if size <= 0 or size > 1_000_000:
                        self._payload_too_large()
                        return
                    raw = self.rfile.read(size)
                    if not verify_signature(self.headers.get("Paddle-Signature", ""), raw, app.webhook_secret):
                        self._send(401, {"error": "invalid_signature"})
                        return
                    payload = json.loads(raw.decode("utf-8"))
                    if not isinstance(payload, dict):
                        raise ValueError("object required")
                    result = handle_event(app.db, payload, app.notify_license)
                    self._send(200, result)
                except (ValueError, UnicodeDecodeError, json.JSONDecodeError):
                    self._send(400, {"error": "invalid_webhook_payload"})
                except Exception:
                    self._send(500, {"error": "webhook_processing_failed"})
                return

            if path == "/api/v1/license/claim":
                if not app.check_rate("claim:" + (self.client_address[0] if self.client_address else "unknown")):
                    self._send(429, {"error": "rate_limit_exceeded", "retry_after_seconds": 60})
                    return
                body = self._body(maximum=16_384)
                if body is None:
                    return
                transaction_id, email = body.get("transaction_id"), body.get("email")
                if not isinstance(transaction_id, str) or not transaction_id.strip() or not isinstance(email, str) or not email.strip():
                    self._send(400, {"error": "invalid_request"})
                    return
                license_row = app.db.get_claim(transaction_id.strip(), email)
                if not license_row:
                    self._send(404, {"error": "license_not_found"})
                    return
                self._send(200, license_row)
                return

            if path == "/api/v1/license/activate":
                body = self._body()
                if body is None:
                    return
                key, device_id = body.get("license_key"), body.get("device_id")
                name = body.get("device_name", "")
                if not all(isinstance(value, str) and value.strip() for value in (key, device_id)) or not isinstance(name, str):
                    self._send(400, {"error": "invalid_request"})
                    return
                license_row = app.db.get_license(key.strip())
                if not license_row:
                    self._send(403, {"error": "invalid_license"})
                    return
                if license_row["status"] not in ("active", "trialing"):
                    self._send(403, {"error": "license_inactive"})
                    return
                ok, count = app.db.activate_device(key.strip(), device_id.strip(), name.strip(), app.devices_limit)
                if not ok:
                    self._send(403, {"error": "device_limit_exceeded", "devices_limit": app.devices_limit})
                    return
                status, result = app.license_status(key.strip())
                result["devices_active"] = count
                self._send(status, result)
                return

            if path == "/api/v1/license/deactivate":
                creds = self._credentials()
                if not creds:
                    return
                removed = app.db.deactivate_device(*creds)
                self._send(200, {"ok": True, "deactivated": removed})
                return

            if path == "/api/v1/ai/summarize":
                creds = self._credentials()
                if not creds:
                    return
                key, _device_id = creds
                if not app.check_rate(key):
                    self._send(429, {"error": "rate_limit_exceeded", "retry_after_seconds": 60})
                    return
                body = self._body(maximum=app.max_pages_chars * 4 + 100_000)
                if body is None:
                    return
                mode, pages = body.get("mode"), body.get("pages_text")
                question, language = body.get("question", ""), body.get("language", "ko")
                if mode not in ("summary", "contract", "qa") or not isinstance(pages, str) or not isinstance(question, str) or not isinstance(language, str):
                    self._send(400, {"error": "invalid_request"})
                    return
                if len(pages) > app.max_pages_chars:
                    self._send(413, {"error": "document_too_large", "max_chars": app.max_pages_chars})
                    return
                if app.db.credits_used(key) >= app.credits_limit:
                    self._send(429, {"error": "credits_exhausted", "credits_used": app.db.credits_used(key), "credits_limit": app.credits_limit})
                    return
                try:
                    result = app.gemini.summarize(mode, pages, question, language)
                except Exception:
                    self._send(502, {"error": "ai_upstream_failed"})
                    return
                used = app.db.consume_credit(key, app.credits_limit)
                if used is None:
                    self._send(429, {"error": "credits_exhausted", "credits_used": app.credits_limit, "credits_limit": app.credits_limit})
                    return
                self._send(200, {"result": result, "credits_used": used, "credits_limit": app.credits_limit})
                return
            self._send(404, {"error": "not_found"})

        def do_PUT(self) -> None:
            self._send(405, {"error": "method_not_allowed"})

        def do_DELETE(self) -> None:
            self._send(405, {"error": "method_not_allowed"})

    return Handler


def create_server(app: ProApplication, host: str = "127.0.0.1", port: int = 8790) -> ThreadingHTTPServer:
    return ThreadingHTTPServer((host, port), make_handler(app))


def _smtp_license_sender(email: str, license_key: str, plan: str) -> None:
    message = EmailMessage()
    message["Subject"] = "DdoddoPDF Pro 라이선스 키"
    message["From"] = os.environ["SMTP_FROM"]
    message["To"] = email
    message.set_content(f"구매하신 DdoddoPDF Pro 라이선스 키입니다.\n\n라이선스 키: {license_key}\n플랜: {plan}\n")
    host, port = os.environ["SMTP_HOST"], int(os.environ["SMTP_PORT"])
    with smtplib.SMTP(host, port, timeout=10) as smtp:
        smtp.starttls()
        smtp.login(os.environ["SMTP_USER"], os.environ["SMTP_PASS"])
        smtp.send_message(message)


def _safe_send_license(sender, email: str, license_key: str, plan: str) -> None:
    try:
        sender(email, license_key, plan)
    except Exception:
        return


def main() -> None:
    db_path = os.environ.get("PRO_DB_PATH", str(Path(__file__).with_name("pro.sqlite3")))
    app = ProApplication(Database(db_path))
    host = os.environ.get("HOST", "127.0.0.1")
    port = int(os.environ.get("PORT", "8790"))
    server = create_server(app, host, port)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()


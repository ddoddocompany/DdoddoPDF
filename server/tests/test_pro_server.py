"""Local HTTP integration tests for the Pro service (no external calls)."""
from __future__ import annotations

import hashlib
import hmac
import http.client
import json
import sys
import tempfile
import threading
import time
import unittest
from unittest.mock import patch
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from app import ProApplication, create_server  # noqa: E402
from db import Database  # noqa: E402
import gemini_proxy  # noqa: E402


class MockGemini:
    def __init__(self):
        self.fail = False
        self.calls = []

    def summarize(self, mode, pages_text, question="", language="ko"):
        self.calls.append((mode, pages_text, question, language))
        if self.fail:
            raise RuntimeError("mock upstream failure")
        return {"title": "테스트", "tldr": ["요약"], "bullets": [], "risks": [],
                "answer": "", "citations": []}


class ProServerTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.db = Database(Path(self.temp.name) / "test.sqlite3")
        self.gemini = MockGemini()
        self.secret = "test-secret-only"
        self.app = ProApplication(self.db, self.gemini, self.secret, credits_limit=20,
                                  devices_limit=3, rate_limit=10, max_pages_chars=400_000)
        self.server = create_server(self.app, "127.0.0.1", 0)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.port = self.server.server_address[1]
        self.license_key = self.activate_subscription()

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(timeout=2)
        self.temp.cleanup()

    def request(self, method, path, body=None, headers=None):
        conn = http.client.HTTPConnection("127.0.0.1", self.port, timeout=5)
        payload = None if body is None else json.dumps(body, ensure_ascii=False).encode("utf-8")
        all_headers = dict(headers or {})
        if payload is not None:
            all_headers["Content-Type"] = "application/json"
        conn.request(method, path, payload, all_headers)
        response = conn.getresponse()
        raw = response.read()
        status = response.status
        conn.close()
        return status, json.loads(raw) if raw else {}

    def signed_webhook(self, payload, ts=None, signature_override=None):
        raw = json.dumps(payload, separators=(",", ":")).encode()
        timestamp = str(ts if ts is not None else int(time.time()))
        signature = signature_override or hmac.new(self.secret.encode(), timestamp.encode() + b":" + raw, hashlib.sha256).hexdigest()
        return self._raw_request(raw, timestamp, signature)

    def _raw_request(self, raw, timestamp, signature):
        conn = http.client.HTTPConnection("127.0.0.1", self.port, timeout=5)
        conn.request("POST", "/webhooks/paddle", raw, {"Content-Type": "application/json",
                     "Paddle-Signature": f"ts={timestamp};h1={signature}"})
        response = conn.getresponse()
        result = json.loads(response.read())
        status = response.status
        conn.close()
        return status, result

    def activate_subscription(self):
        payload = {"event_id": "evt-setup", "event_type": "subscription.activated",
                   "data": {"id": "sub-test", "customer_id": "ctm-test", "custom_data": {"plan": "pro_annual"}}}
        status, result = self.signed_webhook(payload)
        self.assertEqual(status, 200)
        return result["license_key"]

    def auth(self, device="device-1"):
        return {"X-License-Key": self.license_key, "X-Device-Id": device}

    def test_health_contract(self):
        self.assertEqual(self.request("GET", "/health"), (200, {"ok": True, "service": "ddoddopdf-pro", "version": "1.0.0"}))

    def test_paddle_signature_timestamp_and_idempotency(self):
        event = {"event_id": "evt-extra", "event_type": "subscription.created",
                 "data": {"id": "sub-extra", "custom_data": {"plan": "pro_monthly"}}}
        status, first = self.signed_webhook(event)
        self.assertEqual(status, 200)
        status, duplicate = self.signed_webhook(event)
        self.assertEqual(status, 200)
        self.assertTrue(duplicate["duplicate"])
        self.assertEqual(first["license_key"], duplicate.get("license_key", first["license_key"]))
        self.assertEqual(self.signed_webhook({"event_id": "bad", "event_type": "x", "data": {}}, signature_override="0" * 64)[0], 401)
        old = int(time.time()) - 301
        self.assertEqual(self.signed_webhook({"event_id": "old", "event_type": "x", "data": {}}, ts=old)[0], 401)

    def test_devices_limit_deactivate_and_reactivate(self):
        for idx in range(1, 4):
            status, result = self.request("POST", "/api/v1/license/activate", {
                "license_key": self.license_key, "device_id": f"device-{idx}", "device_name": f"PC {idx}"})
            self.assertEqual(status, 200)
            self.assertEqual(result["devices_active"], idx)
        self.assertEqual(self.request("POST", "/api/v1/license/activate", {
            "license_key": self.license_key, "device_id": "device-4", "device_name": "PC 4"}),
            (403, {"error": "device_limit_exceeded", "devices_limit": 3}))
        self.assertEqual(self.request("POST", "/api/v1/license/deactivate", headers=self.auth("device-2"))[0], 200)
        self.assertEqual(self.request("POST", "/api/v1/license/activate", {
            "license_key": self.license_key, "device_id": "device-4", "device_name": "PC 4"})[0], 200)
        self.assertEqual(self.request("GET", "/api/v1/license/status", headers=self.auth("device-1"))[0], 200)

    def test_ai_success_failure_credits_limit_and_no_document_persistence(self):
        self.request("POST", "/api/v1/license/activate", {"license_key": self.license_key, "device_id": "device-1", "device_name": "PC"})
        text = "PRIVATE_DOCUMENT_CANARY"
        status, result = self.request("POST", "/api/v1/ai/summarize", {"mode": "summary", "pages_text": text}, self.auth())
        self.assertEqual(status, 200)
        self.assertEqual(result["credits_used"], 1)
        self.gemini.fail = True
        self.assertEqual(self.request("POST", "/api/v1/ai/summarize", {"mode": "summary", "pages_text": text}, self.auth())[0], 502)
        self.assertEqual(self.db.credits_used(self.license_key), 1)
        with self.db.connection() as conn:
            dump = " ".join(str(tuple(row)) for table in ("licenses", "devices", "credit_usage", "webhook_events")
                            for row in conn.execute(f"SELECT * FROM {table}"))
        self.assertNotIn(text, dump)
        self.assertEqual(self.gemini.calls[0][1], text)
        self.db.consume_credit(self.license_key, 20, month=__import__("db").month_key())
        with self.db.connection() as conn:
            conn.execute("UPDATE credit_usage SET used=20 WHERE license_key=?", (self.license_key,))
        self.gemini.fail = False
        status, result = self.request("POST", "/api/v1/ai/summarize", {"mode": "summary", "pages_text": "x"}, self.auth())
        self.assertEqual(status, 429)
        self.assertEqual(result["error"], "credits_exhausted")

    def test_rate_limit_and_oversize(self):
        self.request("POST", "/api/v1/license/activate", {"license_key": self.license_key, "device_id": "device-1", "device_name": "PC"})
        for _ in range(10):
            self.assertEqual(self.request("POST", "/api/v1/ai/summarize", {"mode": "summary", "pages_text": "x"}, self.auth())[0], 200)
        self.assertEqual(self.request("POST", "/api/v1/ai/summarize", {"mode": "summary", "pages_text": "x"}, self.auth())[0], 429)
        app = self.app
        app.max_pages_chars = 3
        # A fresh application instance avoids the rate limit accumulated above.
        app.rate_limit = 100
        self.assertEqual(self.request("POST", "/api/v1/ai/summarize", {"mode": "summary", "pages_text": "four"}, self.auth())[0], 413)

    def test_canceled_subscription_blocks_license(self):
        event = {"event_id": "evt-cancel", "event_type": "subscription.canceled", "data": {"id": "sub-test"}}
        self.assertEqual(self.signed_webhook(event)[0], 200)
        status, body = self.request("POST", "/api/v1/license/activate", {
            "license_key": self.license_key, "device_id": "device-1", "device_name": "PC"})
        self.assertEqual(status, 403)
        self.assertEqual(body["error"], "license_inactive")

    def test_license_email_hook_and_claim_match(self):
        sent = threading.Event()
        delivered = []
        def sender(email, key, plan):
            delivered.append((email, key, plan))
            sent.set()
        self.app.license_email_sender = sender
        payload = {"event_id": "evt-purchase", "event_type": "subscription.activated", "data": {
            "id": "sub-purchase", "transaction_id": "txn-purchase", "customer_email": "Buyer@Example.com",
            "status": "active", "custom_data": {"plan": "pro_monthly"}}}
        status, result = self.signed_webhook(payload)
        self.assertEqual(status, 200)
        self.assertTrue(sent.wait(1))
        self.assertEqual(delivered, [("Buyer@Example.com", result["license_key"], "pro_monthly")])
        self.assertEqual(self.request("POST", "/api/v1/license/claim", {
            "transaction_id": "txn-purchase", "email": " buyer@example.com "}),
            (200, {"license_key": result["license_key"], "plan": "pro_monthly", "status": "active"}))
        self.assertEqual(self.request("POST", "/api/v1/license/claim", {
            "transaction_id": "txn-purchase", "email": "wrong@example.com"}),
            (404, {"error": "license_not_found"}))
        self.assertEqual(self.request("POST", "/api/v1/license/claim", {
            "transaction_id": "wrong", "email": "buyer@example.com"}),
            (404, {"error": "license_not_found"}))

    def test_existing_database_migration_adds_purchase_columns(self):
        path = Path(self.temp.name) / "legacy.sqlite3"
        import sqlite3
        conn = sqlite3.connect(path)
        conn.execute("""CREATE TABLE licenses (license_key TEXT PRIMARY KEY, customer_id TEXT,
            subscription_id TEXT UNIQUE, plan TEXT NOT NULL, status TEXT NOT NULL, period_end TEXT,
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL)""")
        conn.execute("INSERT INTO licenses VALUES ('legacy-key', 'customer', 'legacy-sub', 'pro_monthly', 'active', NULL, 'now', 'now')")
        conn.commit()
        conn.close()
        migrated = Database(path)
        record = migrated.get_license("legacy-key")
        self.assertEqual(record["license_key"], "legacy-key")
        self.assertIsNone(record["customer_email"])
        self.assertIsNone(record["paddle_transaction_id"])
        self.assertEqual(record["paddle_subscription_id"], "legacy-sub")

    def test_canceled_subscription_not_reactivated_by_late_transaction(self):
        canceled = {"event_id": "evt-status-cancel", "event_type": "subscription.updated",
                    "data": {"id": "sub-test", "status": "canceled"}}
        self.assertEqual(self.signed_webhook(canceled)[0], 200)
        late = {"event_id": "evt-late-transaction", "event_type": "transaction.completed",
                "data": {"id": "txn-late", "subscription_id": "sub-test", "status": "completed"}}
        self.assertEqual(self.signed_webhook(late)[0], 200)
        self.assertEqual(self.db.get_by_subscription("sub-test")["status"], "canceled")

    def test_gemini_api_key_header_and_mode_prompts(self):
        captured = []
        class Response:
            def __enter__(self): return self
            def __exit__(self, *_args): return None
            def read(self):
                return json.dumps({"candidates": [{"content": {"parts": [{"text": json.dumps({
                    "title": "t", "tldr": [], "bullets": [], "risks": [], "answer": "", "citations": []})}]}}]}).encode()
        def fake_urlopen(request, timeout):
            captured.append(request)
            return Response()
        client = gemini_proxy.GeminiClient(api_key="private-test-key")
        with patch.object(gemini_proxy, "urlopen", fake_urlopen):
            for mode in ("summary", "contract", "qa"):
                client.summarize(mode, "[PAGE 1]\n샘플 계약 문서입니다.", "질문")
        for request in captured:
            self.assertNotIn("?key=", request.full_url)
            self.assertEqual(request.get_header("X-goog-api-key"), "private-test-key")
            prompt = json.loads(request.data)["contents"][0]["parts"][0]["text"]
            self.assertIn("[PAGE N]", prompt)
            self.assertIn("15-40", prompt)
            self.assertIn("verbatim", prompt)
        prompts = [json.loads(request.data)["contents"][0]["parts"][0]["text"] for request in captured]
        self.assertIn("auto-renewal", prompts[1])
        self.assertIn("do not guess", prompts[2])

    def test_oversized_http_body_returns_complete_413_then_closes(self):
        self.request("POST", "/api/v1/license/activate", {"license_key": self.license_key,
                     "device_id": "device-1", "device_name": "PC"})
        self.app.max_pages_chars = 1
        raw = b"x" * 120_000
        conn = http.client.HTTPConnection("127.0.0.1", self.port, timeout=5)
        conn.request("POST", "/api/v1/ai/summarize", raw, {
            "Content-Type": "application/json",
            "X-License-Key": self.license_key, "X-Device-Id": "device-1"})
        response = conn.getresponse()
        body = json.loads(response.read())
        self.assertEqual(response.status, 413)
        self.assertEqual(body, {"error": "payload_too_large",
                                "message": "문서가 너무 큽니다. 쪽 범위를 나누어 요청해 주세요."})
        self.assertEqual(response.getheader("Connection"), "close")
        conn.close()


if __name__ == "__main__":
    unittest.main()


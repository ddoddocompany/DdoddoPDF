"""Paddle webhook signature and subscription event handling."""
from __future__ import annotations

import hashlib
import hmac
import json
import secrets
import time
from typing import Any


def verify_signature(header: str, raw_body: bytes, secret: str, now: int | None = None) -> bool:
    try:
        fields = dict(part.split("=", 1) for part in header.split(";") if "=" in part)
        ts, supplied = fields["ts"], fields["h1"]
        timestamp = int(ts)
        if abs((now if now is not None else int(time.time())) - timestamp) > 300:
            return False
        expected = hmac.new(secret.encode(), ts.encode() + b":" + raw_body, hashlib.sha256).hexdigest()
        return hmac.compare_digest(expected, supplied.lower())
    except (KeyError, ValueError, TypeError):
        return False


def _license_key() -> str:
    return "DPDF-" + "-".join(secrets.token_hex(2).upper() for _ in range(4))


def _plan(data: dict[str, Any], fallback: str = "pro_monthly") -> str | None:
    custom = data.get("custom_data") or {}
    if isinstance(custom, dict) and custom.get("plan") in ("pro_monthly", "pro_annual"):
        return custom["plan"]
    items = data.get("items") or data.get("details", {}).get("line_items", [])
    text = json.dumps(items, ensure_ascii=False).lower()
    if "year" in text or "annual" in text:
        return "pro_annual"
    if "month" in text:
        return "pro_monthly"
    return fallback


def handle_event(db, payload: dict[str, Any], license_notifier=None) -> dict[str, Any]:
    event_id = payload.get("event_id") or payload.get("notification_id")
    if not isinstance(event_id, str) or not event_id:
        raise ValueError("missing_event_id")
    if not db.claim_webhook(event_id):
        return {"ok": True, "duplicate": True}
    event_type = payload.get("event_type", "")
    data = payload.get("data") or {}
    if event_type == "transaction.completed":
        subscription_id = data.get("subscription_id")
    else:
        subscription_id = data.get("id") or data.get("subscription_id")
    billing_period = data.get("current_billing_period") or {}
    period_end = data.get("next_billed_at") or billing_period.get("ends_at")
    if event_type in ("subscription.activated", "subscription.created"):
        if not subscription_id:
            raise ValueError("missing_subscription_id")
        existing = db.get_by_subscription(subscription_id)
        if existing:
            incoming = data.get("status")
            status = incoming if incoming in ("active", "trialing", "canceled", "past_due", "paused", "inactive") else existing["status"]
            db.update_subscription(subscription_id, status, _plan(data), period_end)
            return {"ok": True, "license_key": existing["license_key"]}
        incoming = data.get("status", "active")
        status = incoming if incoming in ("active", "trialing", "canceled", "past_due", "paused", "inactive") else "inactive"
        key = _license_key()
        while db.get_license(key):
            key = _license_key()
        customer = data.get("customer") or {}
        email = data.get("customer_email") or (customer.get("email") if isinstance(customer, dict) else None)
        transaction = data.get("transaction") or {}
        transaction_id = data.get("transaction_id") or (transaction.get("id") if isinstance(transaction, dict) else None)
        db.create_license(key, subscription_id, data.get("customer_id"), _plan(data) or "pro_monthly", status,
                          period_end, email if isinstance(email, str) else None,
                          transaction_id if isinstance(transaction_id, str) else None)
        if license_notifier and isinstance(email, str) and email.strip():
            try:
                license_notifier(email.strip(), key, _plan(data) or "pro_monthly")
            except Exception:
                pass
        return {"ok": True, "license_key": key}
    statuses = {
        "subscription.canceled": "canceled",
        "subscription.past_due": "past_due",
        "subscription.paused": "paused",
    }
    if event_type == "subscription.updated":
        incoming = data.get("status")
        status = incoming if incoming in ("active", "trialing", "canceled", "past_due", "paused", "inactive") else "inactive"
        if subscription_id:
            db.update_subscription(subscription_id, status, _plan(data, fallback=""), period_end)
    elif event_type in statuses and subscription_id:
        db.update_subscription(subscription_id, statuses[event_type], _plan(data, fallback=""), period_end)
    elif event_type == "transaction.completed" and subscription_id:
        existing = db.get_by_subscription(subscription_id)
        incoming = data.get("subscription_status") or data.get("status")
        customer = data.get("customer") or {}
        email = data.get("customer_email") or (customer.get("email") if isinstance(customer, dict) else None)
        transaction_id = data.get("transaction_id") or data.get("id")
        db.attach_purchase(subscription_id, transaction_id if isinstance(transaction_id, str) else None,
                           email if isinstance(email, str) else None)
        if existing and license_notifier and isinstance(email, str) and email.strip():
            try:
                license_notifier(email.strip(), existing["license_key"], existing["plan"])
            except Exception:
                pass
        if existing and existing["status"] in ("active", "trialing") and incoming in ("active", "trialing"):
            db.update_subscription(subscription_id, incoming, _plan(data, fallback=""), period_end)
    return {"ok": True}


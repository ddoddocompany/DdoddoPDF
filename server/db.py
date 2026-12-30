"""SQLite persistence for the DdoddoPDF Pro service."""
from __future__ import annotations

import sqlite3
from contextlib import contextmanager
from datetime import datetime, timezone
from pathlib import Path
from typing import Any


def utc_now() -> datetime:
    return datetime.now(timezone.utc)


def month_key(now: datetime | None = None) -> str:
    now = now or utc_now()
    return now.astimezone(timezone.utc).strftime("%Y-%m")


def reset_at(now: datetime | None = None) -> str:
    now = now or utc_now()
    return now.astimezone(timezone.utc).strftime("%Y-%m-01T00:00:00Z")


class Database:
    def __init__(self, path: str | Path):
        self.path = str(path)
        self._initialize()

    def connect(self) -> sqlite3.Connection:
        conn = sqlite3.connect(self.path, timeout=10)
        conn.row_factory = sqlite3.Row
        conn.execute("PRAGMA foreign_keys = ON")
        return conn

    @contextmanager
    def connection(self):
        conn = self.connect()
        try:
            with conn:
                yield conn
        finally:
            conn.close()

    def _initialize(self) -> None:
        Path(self.path).parent.mkdir(parents=True, exist_ok=True)
        with self.connection() as conn:
            conn.executescript("""
                CREATE TABLE IF NOT EXISTS licenses (
                    license_key TEXT PRIMARY KEY,
                    customer_id TEXT,
                    subscription_id TEXT UNIQUE,
                    plan TEXT NOT NULL,
                    status TEXT NOT NULL,
                    period_end TEXT,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS devices (
                    license_key TEXT NOT NULL REFERENCES licenses(license_key) ON DELETE CASCADE,
                    device_id TEXT NOT NULL,
                    device_name TEXT NOT NULL DEFAULT '',
                    created_at TEXT NOT NULL,
                    PRIMARY KEY (license_key, device_id)
                );
                CREATE TABLE IF NOT EXISTS credit_usage (
                    license_key TEXT NOT NULL REFERENCES licenses(license_key) ON DELETE CASCADE,
                    month TEXT NOT NULL,
                    used INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY (license_key, month)
                );
                CREATE TABLE IF NOT EXISTS webhook_events (
                    event_id TEXT PRIMARY KEY,
                    received_at TEXT NOT NULL
                );
            """)
            columns = {row["name"] for row in conn.execute("PRAGMA table_info(licenses)")}
            for name in ("customer_email", "paddle_transaction_id", "paddle_subscription_id"):
                if name not in columns:
                    conn.execute(f"ALTER TABLE licenses ADD COLUMN {name} TEXT")
            conn.execute("UPDATE licenses SET paddle_subscription_id=subscription_id WHERE paddle_subscription_id IS NULL")
            conn.execute("CREATE UNIQUE INDEX IF NOT EXISTS idx_licenses_paddle_transaction_id ON licenses(paddle_transaction_id) WHERE paddle_transaction_id IS NOT NULL")
            conn.execute("CREATE UNIQUE INDEX IF NOT EXISTS idx_licenses_paddle_subscription_id ON licenses(paddle_subscription_id) WHERE paddle_subscription_id IS NOT NULL")

    def create_license(self, key: str, subscription_id: str | None, customer_id: str | None,
                       plan: str, status: str = "active", period_end: str | None = None,
                       customer_email: str | None = None, paddle_transaction_id: str | None = None) -> None:
        now = utc_now().isoformat()
        with self.connection() as conn:
            conn.execute("""INSERT INTO licenses
                (license_key, customer_id, subscription_id, plan, status, period_end, created_at, updated_at,
                 customer_email, paddle_transaction_id, paddle_subscription_id)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)""",
                (key, customer_id, subscription_id, plan, status, period_end, now, now,
                 customer_email.strip().lower() if customer_email else None, paddle_transaction_id, subscription_id))

    def get_claim(self, transaction_id: str, email: str) -> dict[str, Any] | None:
        with self.connection() as conn:
            row = conn.execute("""SELECT license_key, plan, status FROM licenses
                WHERE paddle_transaction_id=? AND lower(customer_email)=?""",
                (transaction_id, email.strip().lower())).fetchone()
            return dict(row) if row else None

    def attach_purchase(self, subscription_id: str, transaction_id: str | None, email: str | None) -> None:
        with self.connection() as conn:
            conn.execute("""UPDATE licenses SET
                paddle_transaction_id=COALESCE(?, paddle_transaction_id),
                customer_email=COALESCE(?, customer_email), updated_at=?
                WHERE subscription_id=?""",
                (transaction_id, email.strip().lower() if email else None, utc_now().isoformat(), subscription_id))

    def get_license(self, key: str) -> dict[str, Any] | None:
        with self.connection() as conn:
            row = conn.execute("SELECT * FROM licenses WHERE license_key=?", (key,)).fetchone()
            return dict(row) if row else None

    def get_by_subscription(self, subscription_id: str) -> dict[str, Any] | None:
        with self.connection() as conn:
            row = conn.execute("SELECT * FROM licenses WHERE subscription_id=?", (subscription_id,)).fetchone()
            return dict(row) if row else None

    def update_subscription(self, subscription_id: str, status: str, plan: str | None = None,
                            period_end: str | None = None) -> bool:
        with self.connection() as conn:
            row = conn.execute("SELECT plan FROM licenses WHERE subscription_id=?", (subscription_id,)).fetchone()
            if not row:
                return False
            conn.execute("UPDATE licenses SET status=?, plan=?, period_end=COALESCE(?, period_end), updated_at=? WHERE subscription_id=?",
                         (status, plan or row["plan"], period_end, utc_now().isoformat(), subscription_id))
            return True

    def claim_webhook(self, event_id: str) -> bool:
        try:
            with self.connection() as conn:
                conn.execute("INSERT INTO webhook_events VALUES (?, ?)", (event_id, utc_now().isoformat()))
            return True
        except sqlite3.IntegrityError:
            return False

    def activate_device(self, key: str, device_id: str, name: str, limit: int) -> tuple[bool, int]:
        with self.connection() as conn:
            exists = conn.execute("SELECT 1 FROM devices WHERE license_key=? AND device_id=?", (key, device_id)).fetchone()
            if not exists:
                count = conn.execute("SELECT COUNT(*) FROM devices WHERE license_key=?", (key,)).fetchone()[0]
                if count >= limit:
                    return False, count
                conn.execute("INSERT INTO devices VALUES (?, ?, ?, ?)", (key, device_id, name, utc_now().isoformat()))
            else:
                conn.execute("UPDATE devices SET device_name=? WHERE license_key=? AND device_id=?", (name, key, device_id))
            count = conn.execute("SELECT COUNT(*) FROM devices WHERE license_key=?", (key,)).fetchone()[0]
            return True, count

    def has_device(self, key: str, device_id: str) -> bool:
        with self.connection() as conn:
            return conn.execute("SELECT 1 FROM devices WHERE license_key=? AND device_id=?", (key, device_id)).fetchone() is not None

    def deactivate_device(self, key: str, device_id: str) -> bool:
        with self.connection() as conn:
            cur = conn.execute("DELETE FROM devices WHERE license_key=? AND device_id=?", (key, device_id))
            return cur.rowcount > 0

    def device_count(self, key: str) -> int:
        with self.connection() as conn:
            return int(conn.execute("SELECT COUNT(*) FROM devices WHERE license_key=?", (key,)).fetchone()[0])

    def credits_used(self, key: str, month: str | None = None) -> int:
        with self.connection() as conn:
            row = conn.execute("SELECT used FROM credit_usage WHERE license_key=? AND month=?", (key, month or month_key())).fetchone()
            return int(row[0]) if row else 0

    def consume_credit(self, key: str, limit: int, month: str | None = None) -> int | None:
        month = month or month_key()
        with self.connection() as conn:
            conn.execute("INSERT OR IGNORE INTO credit_usage VALUES (?, ?, 0)", (key, month))
            cur = conn.execute("UPDATE credit_usage SET used=used+1 WHERE license_key=? AND month=? AND used < ?", (key, month, limit))
            if not cur.rowcount:
                return None
            return int(conn.execute("SELECT used FROM credit_usage WHERE license_key=? AND month=?", (key, month)).fetchone()[0])


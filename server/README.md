# DdoddoPDF Pro server

Python 3.10+ standard-library service for Paddle subscription events, device-bound license activation, and Gemini document analysis. No package installation is required.

## Run locally

```sh
cd server
PADDLE_WEBHOOK_SECRET='your-webhook-secret' GEMINI_API_KEY='your-gemini-key' python3 app.py
```

The process listens on `127.0.0.1:8790` by default. Set `HOST=0.0.0.0` only behind a TLS reverse proxy with firewall rules. The SQLite database defaults to `server/pro.sqlite3`; set `PRO_DB_PATH` to a persistent writable path for deployment.

## API

* `GET /health` returns service and version.
* `POST /webhooks/paddle` accepts Paddle notifications signed with `Paddle-Signature: ts=<unix>;h1=<hex>`. Configure the webhook secret in the environment. Events are deduplicated by `event_id`.
* `POST /api/v1/license/activate` takes `license_key`, `device_id`, and `device_name` JSON properties.
* `POST /api/v1/license/claim` takes `transaction_id` and `email`. It returns `license_key`, `plan`, and `status` only when both match the stored Paddle purchase; non-matches return the same 404 response. Requests are rate limited by client IP.
* `GET /api/v1/license/status` uses `X-License-Key` and `X-Device-Id` headers.
* `POST /api/v1/license/deactivate` uses the same headers to release the current device slot.
* `POST /api/v1/ai/summarize` uses the same headers and accepts `mode`, `pages_text`, optional `question`, and `language`. Documents over 400,000 characters are rejected. A credit is charged only after a successful Gemini response. Document text is never written to SQLite or request logs.

Plans can be set by Paddle `data.custom_data.plan` to `pro_monthly` or `pro_annual`. When absent, item metadata containing `year` or `annual` selects the annual plan; activation otherwise defaults to monthly. Existing subscriptions keep their stored plan when renewal events omit recognizable billing interval metadata. Gemini requests above 100,000 document characters use `GEMINI_LARGE_MODEL`.

For automatic license delivery, set `SMTP_HOST`, `SMTP_PORT`, `SMTP_USER`, `SMTP_PASS`, and `SMTP_FROM`. The server sends the license email asynchronously when a new subscription license is created and a customer email is present. If any setting is missing, email delivery is skipped; the purchase claim API remains available when Paddle transaction and customer email details have been received.

## OCI shared-host deployment

1. Install Python 3 and create a dedicated unprivileged `ddoddopdf` account.
2. Copy `server/` to `/opt/ddoddopdf/server`, create `/var/lib/ddoddopdf`, and grant that account write access to the data directory.
3. Copy `deploy/env.example` to `/etc/ddoddopdf/pro.env`; replace both placeholder values with secrets from the Paddle and Google consoles. Keep this file readable only by root and the service account. Never commit real secrets.
4. Review and install `deploy/ddoddopdf-pro.service` as `/etc/systemd/system/ddoddopdf-pro.service`, then run `systemctl daemon-reload` and enable/start the unit.
5. Put a TLS reverse proxy in front of `127.0.0.1:8790`. Configure Paddle to send subscription events to `/webhooks/paddle` and use the same endpoint secret in `PADDLE_WEBHOOK_SECRET`.
6. Check `GET /health`, inspect service logs for operational errors, and back up `/var/lib/ddoddopdf/pro.sqlite3` securely.

The systemd template intentionally contains no credentials. The service binds to loopback by default and uses SQLite for license, device, monthly usage, and webhook idempotency data.

## Tests

From the repository root:

```sh
python -m unittest discover -s server\tests -v
```

Tests start an ephemeral local HTTP server, use a temporary SQLite database, and stub Gemini, so they make no external requests.

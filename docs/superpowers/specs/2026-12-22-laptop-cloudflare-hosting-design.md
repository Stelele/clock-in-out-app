# Laptop + Cloudflare Tunnel hosting

## Intent

Run the clock-in pilot on the always-on laptop at home (`laptop`, 192.168.1.250) instead of
paying for DigitalOcean, and expose it publicly on `giftmugweni.com` through a named
Cloudflare tunnel.

## Topology

```
                       Internet
                          │ HTTPS
                          ▼
                 Cloudflare edge  (giftmugweni.com, Free plan)
                          │ named tunnel (token, remotely managed)
                          ▼
        ┌──────────────── laptop 192.168.1.250 ────────────────┐
        │  cloudflared (docker, restart: unless-stopped)        │
        │      └── clock.giftmugweni.com → site:80              │
        │                                                      │
        │  site : nginx serving the built Nuxt SPA              │
        │         ├── /api/*  → api:8080 (path kept)           │
        │         └── /health → api:8080                       │
        │  api  : ClockIn API image                            │
        │         volume clock-in-data → SQLite + uploads      │
        └──────────────────────────────────────────────────────┘
```

## Goals

- Everything (API + PWA) reachable at `https://clock.giftmugweni.com`, API under `/api`.
- Survives laptop reboot: all containers `restart: unless-stopped`.
- Data (SQLite, uploaded photos) on a named Docker volume, not inside the container.
- One command to deploy: `infrastructure/scripts/deploy-laptop.sh`.

## Non-goals

- No DigitalOcean changes: the existing Pulumi stack stays untouched and undeployed.
- No HA, no monitoring, no backups (the laptop's disk is the only copy for now).
- No CI deploy to the laptop in this change.

## Constraints

- The API already routes everything under `/api/...` plus `/health`, so nginx proxies
  without rewriting paths.
- The frontend is a static SPA (`ssr: false`), so `nuxt generate` + nginx is enough.
- The SPA's API base URL is baked at build time (`NUXT_PUBLIC_API_BASE_URL`); the deploy
  builds it as the public origin.
- The laptop has Docker, passwordless sudo and 202 GB free; `cloudflared` runs in Docker,
  so nothing is installed on the host.
- `giftmugweni.com` is the active Cloudflare zone; the tunnel token is a secret and lives
  only in the laptop's `.env` (never in the repo).

## Approaches

| Approach | Trade-off | Verdict |
|---|---|---|
| A. Everything on laptop, one tunnel hostname, nginx routes `/api` | One deploy target, one DNS record, matches how the app already splits `/api` | **Picked** |
| B. API on laptop, site on Cloudflare Pages | Better site uptime, but two deploy pipelines and a second account surface | Rejected: more moving parts for a pilot |
| C. Quick tunnel (`trycloudflare.com`) | No account needed, but the URL changes every restart | Rejected: kiosk needs a stable URL |

## Decisions

- Hostname: `clock.giftmugweni.com` (owner's pick), API under `/api`.
- Tunnel: named, remotely managed (`config_src: cloudflare`), token in the compose `.env`.
- Site: nginx container serving the generated Nuxt SPA, proxying `/api` and `/health`.
- API: built from `backend/`, `clock-in-data` volume at `/app/data`.
- Compose file lives at `infrastructure/local/docker-compose.yml`; the deploy script
  rsyncs the repo to the laptop and runs compose there.
- DigitalOcean Pulumi stack is left as-is.

## What is left to the builder

- Exact nginx cache headers, upload-size limit and health-check wiring.
- Secret generation on first deploy (signing key, admin passwords).
- Cloudflare tunnel creation, ingress config and DNS record via the Cloudflare tools.

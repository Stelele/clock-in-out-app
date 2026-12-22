# Laptop + Cloudflare Tunnel hosting Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Run the clock-in pilot on the home laptop and expose it at `https://clock.giftmugweni.com` through a named Cloudflare tunnel.

**Architecture:** Docker Compose on the laptop runs three containers: `cloudflared` (the tunnel), `site` (nginx serving the generated Nuxt SPA and proxying `/api` + `/health` to the API) and `api` (the .NET API with its SQLite database and uploads on a named volume). A deploy script rsyncs the repo from the dev machine and rebuilds the stack remotely.

**Tech Stack:** .NET 10, Nuxt 4 (static SPA), nginx, Docker Compose, cloudflared, Cloudflare Tunnel + DNS.

**Spec:** `docs/superpowers/specs/2026-12-22-laptop-cloudflare-hosting-design.md`

## Global Constraints

- Public origin: `https://clock.giftmugweni.com`; API stays under the `/api` prefix it already uses.
- Laptop: `ssh laptop` → `192.168.1.250`, user `gift`, Docker 29.9, passwordless sudo.
- `TUNNEL_TOKEN` is a secret: only in `/home/gift/clock-in-out-app/infrastructure/local/.env` on the laptop, never committed.
- No changes to the DigitalOcean Pulumi stack or its workflows.
- Containers restart with the laptop (`restart: unless-stopped`).

## Review Focus

- A deep link like `/sheet` reloaded in the PWA must return the SPA, not 404.
- `/api/punches` must reach the API with its path intact (no double or stripped prefix).
- A photo upload larger than 1 MB must not be rejected by nginx.
- SQLite rows and uploaded photos must survive `docker compose down` + `up`.
- `cloudflared` must resolve `site` by its compose service name.
- A stale service worker must not serve the old SPA after a deploy.

---

### Task 1: Frontend production image

**Files:**
- Create: `frontend/Dockerfile`
- Create: `frontend/nginx.conf`

**Interfaces:**
- Produces: an image that serves the SPA on port 80 and proxies `/api/` and `/health` to `http://api:8080`.

- [ ] **Step 1: Write `frontend/nginx.conf`**

```nginx
server {
    listen 80;
    server_name _;
    root /usr/share/nginx/html;
    index index.html;
    client_max_body_size 10m;

    location /api/ {
        proxy_pass http://api:8080;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
    }

    location = /health {
        proxy_pass http://api:8080;
    }

    location = /sw.js {
        add_header Cache-Control "no-cache";
        try_files $uri =404;
    }

    location / {
        try_files $uri $uri/ /index.html;
    }
}
```

- [ ] **Step 2: Write `frontend/Dockerfile`**

```dockerfile
FROM node:24-alpine AS build
WORKDIR /app
RUN npm install -g pnpm@10
COPY package.json pnpm-lock.yaml pnpm-workspace.yaml ./
RUN pnpm install --frozen-lockfile
COPY . .
ARG NUXT_PUBLIC_API_BASE_URL=https://clock.giftmugweni.com
ENV NUXT_PUBLIC_API_BASE_URL=$NUXT_PUBLIC_API_BASE_URL
RUN pnpm generate

FROM nginx:alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/.output/public /usr/share/nginx/html
```

- [ ] **Step 3: Build the image**

Run: `docker build -t clock-in-site:test frontend`
Expected: build succeeds; the generate step writes `.output/public`.

- [ ] **Step 4: Smoke-test the image (API proxy can fail, static files must not)**

Run: `docker run --rm -d --name site-test -p 127.0.0.1::80 clock-in-site:test`, then curl `/` and `/sheet`.
Expected: both return the SPA HTML (`200`), proving the SPA fallback. Remove the container after.

- [ ] **Step 5: Commit**

```bash
git add frontend/Dockerfile frontend/nginx.conf
git commit -m "feat(frontend): production image with SPA fallback and API proxy"
```

### Task 2: Local compose stack

**Files:**
- Create: `infrastructure/local/docker-compose.yml`
- Create: `infrastructure/local/.env.example`
- Create: `infrastructure/local/.gitignore`

**Interfaces:**
- Consumes: Task 1's frontend image.
- Produces: service names `api`, `site`, `cloudflared`; volume `clock-in-data`; `.env` keys `TUNNEL_TOKEN`, `SITE_ORIGIN`, `AUTH_SIGNING_KEY`, `HEAD_PASSWORD`, `DEPUTY_PASSWORD`.

- [ ] **Step 1: Write `infrastructure/local/docker-compose.yml`**

```yaml
name: clock-in
services:
  api:
    build: ../../backend
    restart: unless-stopped
    environment:
      ASPNETCORE_ENVIRONMENT: Production
      ConnectionStrings__Default: Data Source=/app/data/clockin.db
      Storage__UploadsDirectory: /app/data/uploads
      Auth__Issuer: ClockIn.Api
      Auth__Audience: ClockIn.Api
      Auth__TokenLifetimeHours: "12"
      Auth__SigningKey: ${AUTH_SIGNING_KEY:?set AUTH_SIGNING_KEY}
      Auth__Admins__0__Username: head
      Auth__Admins__0__Password: ${HEAD_PASSWORD:?set HEAD_PASSWORD}
      Auth__Admins__1__Username: deputy
      Auth__Admins__1__Password: ${DEPUTY_PASSWORD:?set DEPUTY_PASSWORD}
    volumes:
      - clock-in-data:/app/data
    healthcheck:
      test: ["CMD-SHELL", "bash -c 'cat < /dev/null > /dev/tcp/127.0.0.1/8080'"]
      interval: 30s
      timeout: 5s
      retries: 3
      start_period: 20s

  site:
    build:
      context: ../../frontend
      args:
        NUXT_PUBLIC_API_BASE_URL: ${SITE_ORIGIN:-https://clock.giftmugweni.com}
    restart: unless-stopped
    depends_on:
      - api
    ports:
      - "8083:80"

  cloudflared:
    image: cloudflare/cloudflared:2026.10.1
    restart: unless-stopped
    command: tunnel --no-autoupdate run --token ${TUNNEL_TOKEN:?set TUNNEL_TOKEN}
    depends_on:
      - site

volumes:
  clock-in-data:
    name: clock-in-data
```

- [ ] **Step 2: Write `infrastructure/local/.env.example`**

```dotenv
# Copy to .env on the laptop and fill in. Never commit .env.
TUNNEL_TOKEN=
SITE_ORIGIN=https://clock.giftmugweni.com
AUTH_SIGNING_KEY=
HEAD_PASSWORD=
DEPUTY_PASSWORD=
```

- [ ] **Step 3: Write `infrastructure/local/.gitignore`**

```
.env
```

- [ ] **Step 4: Validate the compose file**

Run: `cd infrastructure/local && cp .env.example .env && docker compose config -q`
Expected: exit 0 (the `:?` checks pass with placeholder values). Delete the temporary `.env`.

- [ ] **Step 5: Commit**

```bash
git add infrastructure/local
git commit -m "feat(infra): local compose stack for the laptop deployment"
```

### Task 3: Deploy script

**Files:**
- Create: `infrastructure/scripts/deploy-laptop.sh`

**Interfaces:**
- Consumes: Task 2's compose file and `.env` conventions.
- Produces: one command that syncs, builds, starts and health-checks.

- [ ] **Step 1: Write the script**

It must: `set -euo pipefail`; use `LAPTOP_HOST=${LAPTOP_HOST:-laptop}` and `REMOTE_DIR=${REMOTE_DIR:-clock-in-out-app}`; `rsync -az --delete` the repo (excluding `.git`, `node_modules`, `dist`, `bin`, `obj`, `.env`) to `$LAPTOP_HOST:~/$REMOTE_DIR`; create `.env` on the laptop from `.env.example` with generated secrets if missing (`openssl rand -base64 32` for the signing key, `openssl rand -hex 12` for passwords) and fail with a clear message if `TUNNEL_TOKEN` is empty; run `docker compose -f infrastructure/local/docker-compose.yml up -d --build`; then poll `curl -fsS http://127.0.0.1:8083/health` on the laptop for up to 60 s and print the public URL.

- [ ] **Step 2: Shellcheck / dry-run**

Run: `bash -n infrastructure/scripts/deploy-laptop.sh`
Expected: exit 0.

- [ ] **Step 3: Commit**

```bash
git add infrastructure/scripts/deploy-laptop.sh
git commit -m "feat(infra): one-command deploy to the laptop"
```

### Task 4: Cloudflare tunnel and DNS

**Files:** none (Cloudflare state).

- [ ] **Step 1: Create the tunnel**

Use the Cloudflare tools: `tunnels_create` with `name: clock-in-laptop`, `config_src: cloudflare` in account `07e0cf4e7092208301d9db7ca03e3a77`.
Expected: a tunnel id.

- [ ] **Step 2: Configure ingress**

`tunnels_config_update` with `ingress: [{ hostname: "clock.giftmugweni.com", service: "http://site:80" }, { service: "http_status:404" }]`.
Expected: the config reads back with one hostname rule.

- [ ] **Step 3: Create DNS**

`dns_records_create` in zone `b5ddc47f934ad6a572fba57177c9987f`: `CNAME clock → <tunnel_id>.cfargotunnel.com`, `proxied: true`.
Expected: `dig +short clock.giftmugweni.com` returns Cloudflare edge IPs.

- [ ] **Step 4: Put the token in the laptop `.env`**

`tunnels_token_get` → write the token over SSH into the laptop's `.env` (never into the repo).

### Task 5: End-to-end verification

- [ ] **Step 1: Deploy** `bash infrastructure/scripts/deploy-laptop.sh`
- [ ] **Step 2: Public checks** `curl -fsS https://clock.giftmugweni.com/health` returns `{"status":"ok"}`; `/` returns the SPA; a deep link `/sheet` returns the SPA.
- [ ] **Step 3: API through the tunnel** `curl -fsS -X POST https://clock.giftmugweni.com/api/auth/login -H 'content-type: application/json' -d '{"username":"head","password":"<HEAD_PASSWORD>"}'` returns a token.
- [ ] **Step 4: Persistence** create a punch or write a marker row, `ssh laptop 'cd clock-in-out-app && docker compose -f infrastructure/local/docker-compose.yml restart'`, confirm the data is still there.
- [ ] **Step 5: Reboot-proofing** `ssh laptop 'sudo systemctl is-enabled docker'` is `enabled`.

## Self-Review

- Spec coverage: tunnel (Task 4), laptop deployment (Tasks 2, 3), site + API routing (Task 1), data volume (Task 2), verification (Task 5). The DigitalOcean non-goal is honored: no task touches it.
- Type consistency: service names `api`/`site`/`cloudflared` and volume `clock-in-data` are used identically in compose, nginx and the tunnel config.
- Review Focus items each map to a check: deep link → Task 5 Step 2; path intact → Task 5 Step 3; upload size → nginx `client_max_body_size`; persistence → Task 5 Step 4; service-name resolution → tunnel config + Task 5 Step 2; stale service worker → nginx `sw.js` no-cache.

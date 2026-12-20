# Hosting & CI — Design

Date: 2026-12-20 · Status: approved 2026-12-21 (issue #2) · Scope: Pulumi hosting setup + GitHub CI/CD in `infrastructure/`

## Intent

Prepare the pilot for cloud hosting without touching the shared droplet by hand: one
Pulumi program owns the app's cloud resources and remote deploy steps, and GitHub
Actions tests every PR, previews infra changes, and ships `main` to production.

```
        DEVELOP                                      PRODUCTION
 ┌───────────────────┐                     ┌──────────────────────────────────────┐
 │ feature branch    │  PR: ci + preview   │  DigitalOcean shared droplet          │
 │  → tests, preview │ ──────────────────► │  165.232.33.196 (nginx 1.24, Ubuntu)  │
 └───────────────────┘  merge (green)      │   /opt/clock-in  ── docker compose    │
                                           │   127.0.0.1:8082 → API container      │
                                           │   volume clock-in-data (SQLite+photos)│
                                           │   vhost → api.165.232.33.196.sslip.io │
                                           └──────────────────────────────────────┘
                                                       ▲
      main push → ci → publish ghcr.io/stelele/clock-in-api@sha256:…
                                           │ deploy.yml (workflow_run)
                                           ▼
                                           ┌──────────────────────────────────────┐
                                           │  DO App Platform static site          │
                                           │  clock-in-site (catchall index.html)  │
                                           │  ← Stelele/clock-in-out-site-build    │
                                           └──────────────────────────────────────┘
```

## Decisions

| Topic | Choice | Why |
|---|---|---|
| Topology | **Falalo-style split** — API on the shared droplet `165.232.33.196`; frontend on DO App Platform static site | Owner pick (Option B + shared droplet) |
| Domain | No real domain yet → API host `api.165.232.33.196.sslip.io` (configurable `apiDomain`); site on App Platform default `*.ondigitalocean.app` (configurable `siteDomain`) | Owner pick: sslip.io until a domain exists |
| Droplet | **Existing** shared droplet (not created by Pulumi): `/opt/clock-in`, loopback port `8082`, container memory cap `256m`, Docker volume `clock-in-data` | Shared 1 GB box already running RADIUSDesk + class-booking (384m) |
| Persistence | SQLite `/app/data/clockin.db` + photo uploads `/app/data/uploads` both on the `clock-in-data` volume | Pilot stores photos locally (R2 deferred) |
| Secrets | **Pulumi ESC** env `clock-in-out-app/prod` imported by the stack; GitHub holds only `PULUMI_ACCESS_TOKEN` + OCR secrets | Owner decision 2026-12-20: secrets live in Pulumi Cloud |
| State | Pulumi Cloud, org `giftmugweni-gmail-com-org`, stack `clock-in-out-app/prod` | Same account falalo uses; GitHub holds only the access token |
| CI runner | GitHub-hosted `ubuntu-latest` (public repo = free, no self-hosted runner setup) | falalo used self-hosted only because it was private |
| Image | `ghcr.io/stelele/clock-in-api`, published by commit `:<sha>` + `:latest`, deployed **by digest** | Deploy must never be a mutable-tag no-op |
| SPA routing | App Platform static site uses `catchall_document: index.html` | Nuxt SPA routes (`/dashboard`, `/sheet`, `/import`) must survive refresh |
| Frontend PWA | Build-time `NUXT_PUBLIC_API_BASE_URL` = stack output `apiBaseUrl`; `pnpm generate` → `.output/public` | Nuxt builds runtimeConfig public values in at generate time |
| Cross-origin | Keep pilot permissive CORS (`AllowAnyOrigin`) | Already in `Program.cs`; tightening is deferred production work |

## Repository layout

```
clock-in-out-app/
├── backend/
│   ├── Dockerfile                    # NEW: dotnet 10 sdk publish → aspnet runtime
│   └── ClockIn.Api/…                 # unchanged app (already has /health, config env overrides)
├── frontend/…                        # unchanged; CI uses pnpm (lockfile v9)
├── infrastructure/
│   ├── Pulumi.yaml                   # project clock-in-out-app, runtime dotnet, main Infra/
│   ├── Pulumi.prod.yaml              # environment: [clock-in-out-app/prod] + non-secret config
│   ├── docker-compose.yml            # api image digest, .env, 127.0.0.1:8082:8080, volume
│   ├── Infra/                        # ClockInStack, StaticSite, Deploy, NginxVhost, EnvFile, ApiHost
│   ├── Tests/                        # xUnit + Pulumi mocks + workflow YAML assertions
│   ├── remote/verify-image.sh        # running image == expected digest and /health answers
│   └── scripts/                      # lib bootstrap verify publish-site release-site resolve-image
├── docs/operations/deploy.md         # NEW: runbook (first deploy, rollback, domain move, secrets)
└── .github/workflows/
    ├── ci.yml                        # backend · frontend · docker · infra → publish on main
    ├── infra-preview.yml             # pulumi preview on PRs touching infrastructure/**
    ├── deploy.yml                    # workflow_run on green ci main / manual rollback dispatch
    └── ocr-review.yml                # reusable Stelele/ocr-review gate
```

## Secrets & config

```
 Pulumi ESC env: clock-in-out-app/prod
 ┌──────────────────────────────────────────────────────────────────────────────┐
 │ environmentVariables                                                         │
 │   DIGITALOCEAN_TOKEN          Pulumi provider + App Platform release API     │
 │   SITE_BUILD_DEPLOY_KEY       private key: write access to build repo        │
 │ pulumiConfig (project clock-in-out-app)                                      │
 │   deploySshPrivateKey  🔒     SSH key authorized on 165.232.33.196           │
 │   authSigningKey       🔒     JWT signing key (≥ 32 bytes)                   │
 │   headPassword         🔒     head admin password                            │
 │   deputyPassword       🔒     deputy admin password                          │
 └──────────────────────────────────────────────────────────────────────────────┘
        │ imported by Pulumi.prod.yaml  → `pulumi up` gets secrets automatically
        │ `pulumi env run …`            → frontend job gets DO token + deploy key
        ▼
 GitHub (Stelele/clock-in-out-app)
   secret  PULUMI_ACCESS_TOKEN      (+ OCR_LLM_* for the review gate)
   vars    PULUMI_STACK = giftmugweni-gmail-com-org/clock-in-out-app/prod
           PULUMI_ENV   = giftmugweni-gmail-com-org/clock-in-out-app/prod
```

Non-secret config (`Pulumi.prod.yaml`): `dropletHost: 165.232.33.196`, `dropletUser: root`,
`region: lon`, optional `apiDomain` / `siteDomain`.

First-time seeding (`bootstrap.sh`): the owner supplies `DIGITALOCEAN_TOKEN`,
`HEAD_PASSWORD`, `DEPUTY_PASSWORD`; the script generates `authSigningKey` (48 random bytes)
plus the droplet and build-repo SSH keypairs, stores every secret in ESC, and prints the
public keys to install (droplet `authorized_keys`, build repo deploy key).

`GHCR_USER=stelele` and `GHCR_TOKEN=${{ github.token }}` stay job env — the ephemeral
`GITHUB_TOKEN` is not a stored secret and the droplet pulls with the deploy job's own
token (`packages: read`).

## Deploy chain (Pulumi Command Remote over SSH; each step depends on the previous)

| Step | What it does | Trigger key |
|---|---|---|
| `ghcr-login` | `docker login ghcr.io` on the droplet with the job token (stdin) | every deploy |
| `write-env` | writes `/opt/clock-in/.env` (0600) from ESC secrets, stdin | env SHA-256 |
| `copy-compose` · `copy-verify` | parallel-safe copies of `docker-compose.yml` / `verify-image.sh` | file SHA-256 |
| `compose-up` | `docker compose pull -q && up -d` with the pinned digest; verify running image + `/health` | image digest + env hash |
| `vhost-http` | writes HTTP-only vhost **only if** `/etc/letsencrypt/live/<api host>` is absent | api host |
| `certbot` | `certbot certonly --webroot -w /var/www/certbot -d <api host>` (idempotent) | api host |
| `vhost-tls` | writes final nginx vhost (`listen 443 ssl http2`, `client_max_body_size 8m`, proxy `127.0.0.1:8082`) + `nginx -t` + reload | rendered vhost hash |
| `smoke` | `curl -fsS https://<api host>/health` | image digest + env hash |

`.env` contents: production environment, `ConnectionStrings__Default=Data Source=/app/data/clockin.db`,
`Storage__UploadsDirectory=/app/data/uploads`, fixed issuer/audience/lifetime, and the
ESC secrets mapped to `Auth__SigningKey`, `Auth__Admins__0__Password` (head),
`Auth__Admins__1__Password` (deputy).

## CI / CD flow

```
 PR (any branch)                          main push (merge)
 ───────────────                          ─────────────────
 ci.yml                                   ci.yml
  backend:  dotnet test                    same gates, then
  frontend: pnpm install --frozen-lockfile  publish: build & push
            typecheck · test · generate     ghcr.io/stelele/clock-in-api:<sha> + latest
  docker:   build image, run container        │
            and curl /health                  ▼
  infra:    dotnet test infrastructure/    deploy.yml (workflow_run ci success, push only)
                                             changes: resolve sha, assert green ci
 infra-preview.yml (paths: infrastructure/**,  backend: resolve digest → pulumi up (ESC)
 .github/workflows/{infra-preview,deploy}.yml)         writes .env, compose, vhost, smoke
  pulumi preview with base commit's image,    frontend: pnpm generate with apiBaseUrl
  comment on PR (skipped for forks / no var)            → publish-site.sh → release-site.sh
```

- **Publish gating**: publish `needs: [backend, frontend, docker, infra]`; a red test never produces an artifact.
- **Deploy gating**: `workflow_run` only deploys pushes whose `ci` concluded success; manual dispatch accepts a full sha only if it is an ancestor of `main` and `ci` is green for it. Pulumi program comes from newest validated commit; image and frontend build come from the target sha.
- **Rollback**: dispatch `deploy.yml` with `sha=<full sha>`.
- **First-time / manual bootstrap** (`infrastructure/scripts/bootstrap.sh`, rerunnable chain ending in `verify.sh`): create public build repo `Stelele/clock-in-out-site-build` with placeholder `index.html` and add the write deploy key; generate `~/.ssh/clock-in-deploy`; **pause until owner adds its public key to `/root/.ssh/authorized_keys` on the shared droplet and SSH answers**; create/seed ESC env; init stack; set `PULUMI_STACK`/`PULUMI_ENV` variables + `PULUMI_ACCESS_TOKEN` secret; verify.
- **verification**: `infrastructure/scripts/verify.sh [--pre-deploy]` checks prerequisites/secrets/staging repo and, after deploy, `https://<api host>/health` + the App Platform site URL.

## Out of scope (recorded, not built here)

| Deferred | Note |
|---|---|
| Live deploy during this change | Needs owner-side SSH key install on the shared droplet + ESC secrets; PR ships the code/scripts/workflows and runbook |
| Serving/displaying photos | Photos persist in the uploads volume, but no public route or dashboard viewer is added here (deferred with consent/access) |
| R2 photo upload / DB backups, uptime alerts, custom domain DNS | R2 + alerts deferred; domain configurable later (move steps in runbook) |
| e2e Playwright suite, lint script | Not in repo yet; CI runs the suites that exist |
| Production CORS allowlist, schedule/early flags, offline roster caching | Deferred v2 items from the pilot review |

## Acceptance

| Check | Expected |
|---|---|
| `dotnet test backend/ClockIn.Api.Tests/ClockIn.Api.Tests.csproj` | all pass (unchanged) |
| `dotnet test infrastructure/Tests/Tests.csproj` | stack/resource, vhost, env-file, workflow guard tests pass |
| `pulumi preview` with mocks / `dotnet build infrastructure/Infra` | clean, no compile warnings |
| `nginx -t` on rendered vhosts inside an Ubuntu 24.04 container (`nginx 1.24`) | syntax ok (uses `listen 443 ssl http2`) |
| `pnpm install --frozen-lockfile && pnpm typecheck && pnpm test && pnpm generate` | pass, `.output/public` produced |
| `docker build -f backend/Dockerfile backend` + run + `curl /health` | `{"status":"ok"}` |
| Workflow YAML review/tests | secrets only `PULUMI_ACCESS_TOKEN`; deploy gated by ci/push; rollback sha check; publish needs tests |

# Deploying the clock-in pilot

One page for the pilot's production setup: what runs where, how to do the first deploy,
how normal deploys and rollbacks work, and how to change domains and secrets.

## Where things run

| Piece | Where | Notes |
| --- | --- | --- |
| API container | shared droplet `165.232.33.196`, `/opt/clock-in` | composition in `infrastructure/docker-compose.yml`; service `api`; loopback `127.0.0.1:8082` → container `8080`; `mem_limit: 256m` |
| Data | Docker volume `clock-in-data` → `/app/data` | SQLite `/app/data/clockin.db`, photos `/app/data/uploads`; survives image swaps |
| API vhost + TLS | droplet nginx, `/etc/nginx/sites-available/clock-in-api` | symlinked into `sites-enabled`; certbot webroot `/var/www/certbot`, certs in `/etc/letsencrypt/live/<api host>/` |
| API image | `ghcr.io/stelele/clock-in-api` | published as `:<commit sha>` + `:latest`; deploys pin the digest `@sha256:…` |
| Static site | DigitalOcean App Platform app `clock-in-site` | built from public repo `Stelele/clock-in-out-site-build`; no App Platform build; `catchall_document: index.html` |
| Pulumi program | `infrastructure/` | project `clock-in-out-app`; stack `giftmugweni-gmail-com-org/clock-in-out-app/prod` |
| Secrets | Pulumi ESC `giftmugweni-gmail-com-org/clock-in-out-app/prod` | `environmentVariables`: `DIGITALOCEAN_TOKEN`, `SITE_BUILD_DEPLOY_KEY`; `pulumiConfig`: `deploySshPrivateKey`, `authSigningKey`, `headPassword`, `deputyPassword` |
| GitHub | `Stelele/clock-in-out-app` | variables `PULUMI_STACK`, `PULUMI_ENV`; only repository secret used by workflows is `PULUMI_ACCESS_TOKEN` (+ OCR secrets) |

The droplet is **shared** with RADIUSDesk, class-booking (`127.0.0.1:8081`) and WireGuard.
Pulumi never creates or manages the droplet, firewall or IP; a deploy touches only
`/opt/clock-in`, the `clock-in-api` vhost, `/var/www/certbot`, loopback port `8082` and the
`clock-in-data` volume.

Hostnames by default: API `https://api.165.232.33.196.sslip.io`, site on its App Platform
`*.ondigitalocean.app` URL. Both are overridable (see [Domains](#domains)).

## First deploy

Prerequisites on the operator's machine: `gh` logged in as the repo owner with admin on the
repo, `pulumi` logged in, `ssh-keygen`, `openssl`, and existing SSH access to the droplet
(`165.232.33.196`).

1. Run the setup:

   ```bash
   bash infrastructure/scripts/bootstrap.sh
   ```

   It is rerunnable and skips anything already done. It:

   - creates the public build repo `Stelele/clock-in-out-site-build` with a placeholder
     `index.html` if missing;
   - generates `~/.ssh/clock-in-deploy` and `~/.ssh/clock-in-site-build`, and adds
     `~/.ssh/clock-in-site-build.pub` to the build repo as a write deploy key titled
     `clock-in-deploy`;
   - prints `~/.ssh/clock-in-deploy.pub` and pauses until you install it in
     `/root/.ssh/authorized_keys` on the droplet, for example:

     ```bash
     ssh root@165.232.33.196 'mkdir -p ~/.ssh && cat >> ~/.ssh/authorized_keys' \
       < ~/.ssh/clock-in-deploy.pub
     ```

     then press Enter;
   - creates the Pulumi stack and ESC environment if missing, prompts for
     `DIGITALOCEAN_TOKEN` (write access), `HEAD_PASSWORD` and `DEPUTY_PASSWORD` (or reads
     them from those environment variables), generates `authSigningKey`, and stores the
     private keys and values in ESC as secrets through stdin;
   - sets GitHub variables `PULUMI_STACK` and `PULUMI_ENV`, and the repository secret
     `PULUMI_ACCESS_TOKEN` if absent (prompts for it, or reads `$PULUMI_ACCESS_TOKEN`);
   - finishes with `verify.sh --pre-deploy`.

2. Land the hosting change on `main` through a PR. The green `ci` push run on `main`
   publishes the image, which triggers `deploy.yml` (see [How a deploy runs](#how-a-deploy-runs)).

3. Confirm everything:

   ```bash
   bash infrastructure/scripts/verify.sh
   ```

   Expect `✓` for every check, including `API answers …/health` and `site answers …`, and
   `everything is set up`.

## How a deploy runs

```
PR ── ci (backend · frontend · docker · infra)      every PR and push to main
      infra-preview (pulumi preview + PR comment)   PRs touching infrastructure/ only
        │
        ▼ merge PR (squash)
main ── ci green ──► publish job: ghcr.io/stelele/clock-in-api:<sha> + :latest
        │
        ▼ workflow_run (push to main, ci conclusion=success)
deploy ── changes: validate sha, resolve digest from the commit tag
          backend: pulumi up
            ssh chain on the droplet:
            ghcr-login → write-env (/opt/clock-in/.env) → copy-compose → copy-verify
            → compose-up (pull digest, up -d, verify-image.sh) → vhost-http
            → certbot → vhost-tls → smoke (https://<api host>/health)
          frontend: pnpm generate → publish-site.sh → push build repo
                    → release-site.sh → App Platform deployment until ACTIVE
```

- PRs never deploy: `deploy.yml` ignores `ci` runs whose event is not `push`, and rollback
  dispatches are checked against `main` and a green `ci` run.
- Each step in the droplet chain reruns when its inputs change (env hash, image digest,
  rendered vhost, droplet host), and a failed step stops the rest.
- The site is generated with `NUXT_PUBLIC_API_BASE_URL` baked from the stack's
  `apiBaseUrl` output, so a frontend deploy always points at the deployed API.
- `infra-preview.yml` runs for PRs touching `infrastructure/**`, itself or `deploy.yml`.
  It skips until `PULUMI_STACK` is set and for fork PRs, and previews with the base commit's
  image digest (or a placeholder digest before the first publish).
- In the Actions UI the progress is `ci` → `deploy`; inspect with:

  ```bash
  gh run list --workflow=ci --limit 5
  gh run list --workflow=deploy --limit 5
  gh run watch "$(gh run list --workflow=deploy --limit 1 --json databaseId --jq '.[0].databaseId')"
  ```

## Rollback

A rollback redeploys an earlier commit's image digest with the current `main` Pulumi
program:

```bash
# full 40-character sha of an earlier green main commit
git fetch origin
git log --first-parent --oneline origin/main | head -20
# pick <full-sha>, then:
gh workflow run deploy.yml --ref main -f sha=<full-sha>
```

The dispatch is refused unless:

- the input `sha` is a full 40-character hex SHA and an ancestor of `main`;
- the dispatch ref is `main`;
- a `workflow_run`-style `ci` push run on `main` for that commit concluded `success`
  (the workflow waits up to a minute for the run record to appear).

The `backend` job checks out the newest `main` Pulumi program and resolves the target
commit's tag to its digest, so no image is rebuilt or retagged. The `frontend` job then
regenerates and releases the site with the same deployed API base URL.

## Domains

Both domains are optional non-secret Pulumi config in `infrastructure/Pulumi.prod.yaml`
(or set with `pulumi config set` under `infrastructure/` and commit the resulting YAML).
Leave them empty for the `sslip.io` API host and the App Platform default site URL.

- **API domain** — set `clock-in-out-app:apiDomain`, for example `api.school.example`:

  ```bash
  pulumi config set apiDomain api.school.example \
    --stack giftmugweni-gmail-com-org/clock-in-out-app/prod --cwd infrastructure
  ```

  Point a DNS `A` (and `AAAA` if used) record at `165.232.33.196`. On the next deploy the
  chain sees `/etc/letsencrypt/live/<new host>` missing, writes the HTTP-only vhost, runs
  certbot with `--webroot -w /var/www/certbot -d <new host>`, then writes the TLS vhost and
  smoke-tests `/health` on the new host.

  Let's Encrypt rate limits apply per registered domain (and `sslip.io` is shared): do not
  churn hostnames repeatedly. If issuance fails often, wait before retrying or use the
  staging CA while testing DNS.

- **Site domain** — set `clock-in-out-app:siteDomain`, for example `clock.school.example`:

  ```bash
  pulumi config set siteDomain clock.school.example \
    --stack giftmugweni-gmail-com-org/clock-in-out-app/prod --cwd infrastructure
  ```

  App Platform then gets `clock.school.example` as `PRIMARY` and `www.clock.school.example`
  as `ALIAS`. Point DNS (`CNAME` for `www`, `ALIAS`/flattened `CNAME` or `A` for apex) at
  the app's default `*.ondigitalocean.app` host from `pulumi stack output siteUrl --stack
  giftmugweni-gmail-com-org/clock-in-out-app/prod --cwd infrastructure`; App Platform
  provisions the certificate after DNS resolves.

Merge the domain change through a PR so CI and deploy run it; `verify.sh` then checks the
new `apiBaseUrl` and `siteUrl`.

## Secrets

Secrets live only in Pulumi ESC (`giftmugweni-gmail-com-org/clock-in-out-app/prod`).
Workflows reference only `secrets.PULUMI_ACCESS_TOKEN`; the ESC environment supplies the
rest to `pulumi up` and to the `pulumi env run` steps. Always write values through stdin so
they never appear in shell history or process argv:

```bash
ESC=giftmugweni-gmail-com-org/clock-in-out-app/prod
printf '%s' "$value" | pulumi env set "$ESC" '<path>' --secret --string -f -
```

Inspect without printing secrets by checking paths (values are not echoed by `verify.sh`):

```bash
pulumi env get "$ESC" 'values.environmentVariables.DIGITALOCEAN_TOKEN' > /dev/null
```

Rotation notes (rerun `bash infrastructure/scripts/verify.sh --pre-deploy` afterwards, and
deploy by merging to `main` or dispatching `deploy.yml`):

- `values.pulumiConfig["clock-in-out-app:authSigningKey"]` — generate
  `openssl rand -base64 48 | tr -d '\n'`. The next deploy rewrites `.env`, recreates the
  container and smoke-tests it; all issued admin JWTs become invalid, so log in again.
- `values.pulumiConfig["clock-in-out-app:headPassword"]` /
  `values.pulumiConfig["clock-in-out-app:deputyPassword"]` — same rerun: the next deploy
  rewrites `.env` and runs `docker compose up -d` (recreates the container).
- `values.environmentVariables.SITE_BUILD_DEPLOY_KEY` — rotate the write deploy key on
  `Stelele/clock-in-out-site-build`: generate a new ed25519 key, add it with title
  `clock-in-deploy` and `--allow-write` (`gh repo deploy-key add … --title clock-in-deploy
  --allow-write`), delete the old key (`gh repo deploy-key list --repo
  Stelele/clock-in-out-site-build` then `gh repo deploy-key delete <id> --repo …`), then
  store the new private key in ESC.
- Droplet SSH key (`deploySshPrivateKey` in ESC) — generate a new
  `~/.ssh/clock-in-deploy` pair, append its `.pub` to `/root/.ssh/authorized_keys` on the
  droplet, store the new private key in ESC, verify SSH, then remove the old public key.
- `values.environmentVariables.DIGITALOCEAN_TOKEN` — replace with a new token in ESC; it is
  used by the Pulumi provider and by `release-site.sh`.
- GitHub secret `PULUMI_ACCESS_TOKEN` — create a new token in Pulumi Cloud and set it
  without echoing:

  ```bash
  read -rs token && printf '%s' "$token" | gh secret set PULUMI_ACCESS_TOKEN \
    --repo Stelele/clock-in-out-app
  ```

  Then update the local CLI login if needed (`pulumi login`).

Any ESC value change alters the Pulumi triggers, so the next `pulumi up` reruns the affected
commands (`write-env`, `compose-up`, `smoke`, `ghcr-login`) without touching unrelated ones.

## Troubleshooting

```bash
# API container logs and state (from the app directory on the droplet)
ssh -i ~/.ssh/clock-in-deploy root@165.232.33.196 \
  'cd /opt/clock-in && docker compose ps && docker compose logs --tail=100 api'

# Which image the container is actually running (compare with the deploy's digest)
ssh -i ~/.ssh/clock-in-deploy root@165.232.33.196 \
  'docker inspect --format "{{.Config.Image}}" "$(cd /opt/clock-in && docker compose ps -q api)"'

# nginx config check and reload
ssh -i ~/.ssh/clock-in-deploy root@165.232.33.196 'nginx -t && systemctl reload nginx'

# Direct API health on the droplet and through the public hostname
curl -fsS http://127.0.0.1:8082/health                       # on the droplet
curl -fsS https://api.165.232.33.196.sslip.io/health         # from anywhere
```

- **Container unhealthy / wrong image** — `verify-image.sh` (also in `/opt/clock-in`) fails
  with `stale image` or `api did not answer /health`; check `docker compose logs api` and
  that the deploy resolved the expected digest in its `Resolve the image digest` step.
- **Certificate / vhost** — certbot must use webroot `/var/www/certbot`; never run
  `certbot --nginx` (it edits nginx config outside Pulumi and breaks the rendered vhosts).
  The HTTP-only vhost must pass `nginx -t` before any certificate exists. Ubuntu 24.04
  nginx 1.24 needs `listen 443 ssl http2;` (not `http2 on;`).
- **Site 404 on refresh** — the App Platform static site must keep
  `catchall_document: index.html`; direct visits to `/dashboard`, `/sheet` and `/import`
  must return the SPA shell.
- **Site calls the wrong API** — `NUXT_PUBLIC_API_BASE_URL` is baked at generate time; check
  the stack's `apiBaseUrl` output and rerun the deploy so `frontend` regenerates the site.
- **Memory** — the droplet has 1 GB shared with RADIUSDesk, class-booking and WireGuard;
  the API is capped at `256m` (`mem_limit`) with `128m` reservation. Do not raise it without
  checking the other services' headroom (`free -m` on the droplet).

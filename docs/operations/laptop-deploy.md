# Laptop deployment (Cloudflare Tunnel)

The pilot runs on the always-on laptop (`ssh laptop`, 192.168.1.250) and is published
at **https://clock.giftmugweni.com** through a named Cloudflare tunnel. The
DigitalOcean Pulumi stack is untouched and not deployed.

```
Internet → Cloudflare edge (giftmugweni.com)
         → tunnel clock-in-laptop
         → cloudflared container
         → site:80 (nginx: SPA + /api + /health proxy)
         → api:8080 (ClockIn API, SQLite + uploads on clock-in-data)
```

## Files

| File | Purpose |
|---|---|
| `frontend/Dockerfile`, `frontend/nginx.conf` | site image: static Nuxt build, SPA fallback, API proxy |
| `infrastructure/local/docker-compose.yml` | the three services + `clock-in-data` volume |
| `infrastructure/local/.env.example` | the env keys (`.env` itself is ignored) |
| `infrastructure/scripts/deploy-laptop.sh` | sync, build, start, health check |

## Deploy

From the repo on the dev machine:

```bash
bash infrastructure/scripts/deploy-laptop.sh
```

It rsyncs the repo to `laptop:~/clock-in-out-app`, keeps the laptop `.env`, runs
`docker-compose up -d --build` and waits for `https://clock.giftmugweni.com/health`.
Override with `LAPTOP_HOST`, `REMOTE_DIR` or `PUBLIC_URL`.

The laptop uses the standalone `docker-compose` (Fedora package); the script detects it.

## Secrets

They live only in `~/clock-in-out-app/infrastructure/local/.env` on the laptop
(mode 600): `TUNNEL_TOKEN`, `AUTH_SIGNING_KEY`, `HEAD_PASSWORD`, `DEPUTY_PASSWORD`.
The admin passwords are what logs in as `head` / `deputy`.

Rotate the tunnel token: Zero Trust dashboard → Networks → Tunnels → `clock-in-laptop`
→ Refresh token, update `TUNNEL_TOKEN` in the laptop `.env`, then re-run the deploy.

## Cloudflare setup (already done)

- Tunnel `clock-in-laptop` (remotely managed), public hostname
  `clock.giftmugweni.com` → `http://site:80`
- DNS `CNAME clock → e84d0fc6-….cfargotunnel.com`, proxied
- Zone `giftmugweni.com` in account `Giftmugweni@gmail.com's Account`

## Verify and stop

```bash
curl -fsS https://clock.giftmugweni.com/health          # {"status":"ok"}
curl -fsS http://192.168.1.250:8083/health               # same, over the LAN
ssh laptop 'cd ~/clock-in-out-app && docker-compose -f infrastructure/local/docker-compose.yml down'
```

`down` keeps the `clock-in-data` volume; add `-v` only to throw the pilot data away.

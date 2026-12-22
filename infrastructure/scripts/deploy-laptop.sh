#!/usr/bin/env bash
# Deploys the clock-in pilot to the home laptop and waits until the public URL answers.
# First run needs TUNNEL_TOKEN exported; later runs reuse the laptop's .env.
set -euo pipefail

repo_root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
laptop=${LAPTOP_HOST:-laptop}
remote_dir=${REMOTE_DIR:-clock-in-out-app}
public_url=${PUBLIC_URL:-https://clock.giftmugweni.com}
compose_file="infrastructure/local/docker-compose.yml"
env_file="$remote_dir/infrastructure/local/.env"

# Fedora ships compose as the standalone docker-compose binary; Docker's own
# installs use the `docker compose` plugin.
if ssh "$laptop" 'docker compose version >/dev/null 2>&1'; then
  compose_cmd="docker compose"
else
  compose_cmd="docker-compose"
fi

ssh "$laptop" "mkdir -p ~/$remote_dir"

# .env holds the secrets and is excluded from the sync, so it survives --delete.
rsync -az --delete \
  --exclude .git \
  --exclude node_modules \
  --exclude dist \
  --exclude .output \
  --exclude .nuxt \
  --exclude bin \
  --exclude obj \
  --exclude .env \
  "$repo_root/" "$laptop:$remote_dir/"

if ! ssh "$laptop" "test -f ~/$env_file"; then
  : "${TUNNEL_TOKEN:?export TUNNEL_TOKEN (the Cloudflare tunnel token) for the first deploy}"
  signing_key=$(openssl rand -base64 32)
  head_password=$(openssl rand -hex 12)
  deputy_password=$(openssl rand -hex 12)
  ssh "$laptop" "umask 077 && cat > ~/$env_file" <<EOF
TUNNEL_TOKEN=$TUNNEL_TOKEN
SITE_ORIGIN=$public_url
AUTH_SIGNING_KEY=$signing_key
HEAD_PASSWORD=$head_password
DEPUTY_PASSWORD=$deputy_password
EOF
  echo "created ~/$env_file with generated secrets"
fi

if ssh "$laptop" "grep -q '^TUNNEL_TOKEN=$' ~/$env_file"; then
  echo "TUNNEL_TOKEN is empty in ~/$env_file: set it before deploying" >&2
  exit 1
fi

ssh "$laptop" "cd ~/$remote_dir && $compose_cmd -f $compose_file up -d --build"

for _ in $(seq 1 30); do
  if curl -fsS "$public_url/health" >/dev/null 2>&1; then
    echo "deployed: $public_url"
    exit 0
  fi
  sleep 2
done

echo "containers are up but $public_url/health did not answer; check:" >&2
echo "  ssh $laptop 'cd ~/$remote_dir && $compose_cmd -f $compose_file logs'" >&2
exit 1

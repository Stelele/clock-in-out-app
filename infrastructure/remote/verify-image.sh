#!/usr/bin/env bash
# Proves the API container on the droplet runs the image the deploy asked for and answers
# /health on loopback. Runs from /opt/clock-in (compose project directory).
#
# Usage: verify-image.sh <expected image reference>
set -euo pipefail

expected="${1:?expected image reference is required}"

container="$(docker compose ps -q api)"
if [[ -z "$container" ]]; then
  echo "no api container is running" >&2
  exit 1
fi

running="$(docker inspect --format '{{.Config.Image}}' "$container")"
if [[ "$running" != "$expected" ]]; then
  echo "stale image: container runs ${running}, expected ${expected}" >&2
  exit 1
fi

for attempt in $(seq 1 30); do
  if curl -fsS -o /dev/null http://127.0.0.1:8082/health; then
    echo "api is healthy on ${expected}"
    exit 0
  fi
  sleep 2
done

echo "api did not answer /health within 60s" >&2
exit 1

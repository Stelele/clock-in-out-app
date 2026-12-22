#!/usr/bin/env bash
# Prints the digest reference (ghcr.io/stelele/clock-in-api@sha256:…) of the image ci published
# for a commit, or nothing if there is none. Used by deploy.yml and infra-preview.yml.
#
# Usage: GH_TOKEN=… resolve-image.sh <full-sha>
set -euo pipefail

sha="$1"
# The registry API, not the REST packages API: the latter needs a classic PAT. No jq: the
# ci image lacks it.
token="$(curl -fsS -u "x:${GH_TOKEN}" \
  "https://ghcr.io/token?service=ghcr.io&scope=repository:stelele/clock-in-api:pull" |
  sed -E 's/.*"token":"([^"]+)".*/\1/')"
digest="$(curl -sSI -H "Authorization: Bearer ${token}" \
  -H 'Accept: application/vnd.oci.image.index.v1+json, application/vnd.docker.distribution.manifest.list.v2+json, application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json' \
  "https://ghcr.io/v2/stelele/clock-in-api/manifests/${sha}" |
  tr -d '\r' | awk -F': ' 'tolower($1) == "docker-content-digest" { print $2 }')"
if [[ "${digest}" =~ ^sha256:[0-9a-f]{64}$ ]]; then
  echo "ghcr.io/stelele/clock-in-api@${digest}"
fi

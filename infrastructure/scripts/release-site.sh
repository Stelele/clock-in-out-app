#!/usr/bin/env bash
# Deploys the build repo's current commit on App Platform and waits until it is live. Run by
# deploy.yml after publish-site.sh, on every deploy: if an earlier run pushed the site but failed
# to release it, the next one still does.
#
# Env: APP_ID (from `pulumi stack output siteAppId`), DIGITALOCEAN_TOKEN.
set -euo pipefail
: "${APP_ID:?APP_ID is required}" "${DIGITALOCEAN_TOKEN:?DIGITALOCEAN_TOKEN is required}"

# api <path> [curl args...]
api() {
  local path="$1"; shift
  # The header comes from a file descriptor, so the token never shows in the process list.
  curl -fsS --retry 3 --max-time 30 -H @<(printf 'Authorization: Bearer %s\n' "$DIGITALOCEAN_TOKEN") \
    -H 'Content-Type: application/json' "$@" "https://api.digitalocean.com/v2/apps/${APP_ID}/${path}"
}

# field <name>: a field of the response's deployment object. Node, because the ci image has no jq.
field() {
  node -e 'const { deployment } = JSON.parse(require("fs").readFileSync(0, "utf8")); console.log(deployment[process.argv[1]])' "$1"
}

id="$(api deployments -X POST -d '{"force_build":true}' | field id)"
if [[ ! "$id" =~ ^[0-9a-f-]{36}$ ]]; then
  echo "App Platform did not return a deployment id" >&2
  exit 1
fi
echo "deployment ${id} started"

phase=unknown
for attempt in $(seq 1 60); do
  # One failed poll says nothing about the deployment: keep the last phase and ask again.
  if latest="$(api "deployments/${id}" | field phase 2> /dev/null)"; then phase="$latest"; fi
  case "$phase" in
    ACTIVE)
      echo "site is live"
      exit 0 ;;
    ERROR | CANCELED | SUPERSEDED)
      echo "deployment ${id} ended as ${phase}" >&2
      exit 1 ;;
  esac
  sleep 10
done
echo "deployment ${id} is still ${phase} after 60 checks" >&2
exit 1

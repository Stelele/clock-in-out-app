#!/usr/bin/env bash
# Checks everything a deploy needs, then (once deployed) that the API and site answer.
# Prints ✓ or ✗ per check, never a secret value; exits 1 if anything is ✗.
# --pre-deploy skips the API and site checks (bootstrap runs it before the first deploy).
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

failures=0
check() { # check <description> <command...>
  local description="$1"; shift
  if "$@" > /dev/null 2>&1; then
    echo "✓ $description"
  else
    echo "✗ $description"
    failures=$((failures + 1))
  fi
}

STACK="$(stack_name)"
ENV_NAME="$(env_name)"
check "PULUMI_STACK is known (env or repo variable)" test -n "$STACK"
check "PULUMI_ENV is known (env or repo variable)" test -n "$ENV_NAME"
check "logged in to Pulumi Cloud" pulumi whoami

secrets="$(gh secret list --repo "$REPO" --json name --jq '.[].name' 2>/dev/null || true)"
for secret in "${GH_SECRETS[@]}"; do
  check "GitHub secret $secret exists" grep -qx "$secret" <<< "$secrets"
done
check "GitHub variable PULUMI_STACK exists" gh variable get PULUMI_STACK --repo "$REPO"
check "GitHub variable PULUMI_ENV exists" gh variable get PULUMI_ENV --repo "$REPO"

# The ESC environment holds every message the deploy needs; only presence is checked here
# (a wrong token surfaces as the first failing pulumi preview/up).
esc_has() {
  [[ -n "$ENV_NAME" ]] && pulumi env get "$ENV_NAME" "$1" > /dev/null 2>&1
}
esc_exists() {
  [[ -n "$ENV_NAME" ]] && pulumi env get "$ENV_NAME" > /dev/null 2>&1
}
check "ESC environment $ENV_NAME exists" esc_exists
for path in \
  "values.environmentVariables.DIGITALOCEAN_TOKEN" \
  "values.environmentVariables.SITE_BUILD_DEPLOY_KEY" \
  'values.pulumiConfig["clock-in-out-app:deploySshPrivateKey"]' \
  'values.pulumiConfig["clock-in-out-app:authSigningKey"]' \
  'values.pulumiConfig["clock-in-out-app:headPassword"]' \
  'values.pulumiConfig["clock-in-out-app:deputyPassword"]'; do
  check "ESC has $path" esc_has "$path"
done

build_repo_public() {
  [[ "$(gh repo view "$SITE_BUILD_REPO" --json visibility --jq .visibility 2>/dev/null)" == PUBLIC ]]
}
check "build repo $SITE_BUILD_REPO is public" build_repo_public

check "build repo has the clock-in-deploy write key" bash -c \
  "gh repo deploy-key list --repo '$SITE_BUILD_REPO' --json title,readOnly --jq '.[] | select(.title == \"clock-in-deploy\" and (.readOnly | not)) | .title' | grep -q ."

droplet_host="$(pulumi config get dropletHost --stack "$STACK" --cwd "$INFRA_DIR" 2>/dev/null || true)"
droplet_user="$(pulumi config get dropletUser --stack "$STACK" --cwd "$INFRA_DIR" 2>/dev/null || true)"
droplet_user="${droplet_user:-root}"
droplet_ssh() {
  [[ -n "$droplet_host" ]] || return 1
  ssh -i "$HOME/.ssh/clock-in-deploy" -o BatchMode=yes -o ConnectTimeout=10 -o StrictHostKeyChecking=accept-new \
    "$droplet_user@$droplet_host" true
}
check "SSH to ${droplet_user}@${droplet_host:-unset} with the deploy key" droplet_ssh

if [[ "${1:-}" == "--pre-deploy" ]]; then
  echo "· skipped the API and site checks (--pre-deploy)"
else
  api_base="$(pulumi stack output apiBaseUrl --stack "$STACK" --cwd "$INFRA_DIR" 2>/dev/null || true)"
  site_url="$(pulumi stack output siteUrl --stack "$STACK" --cwd "$INFRA_DIR" 2>/dev/null || true)"
  if [[ -z "$api_base" || -z "$site_url" ]]; then
    echo "✗ not deployed yet (missing apiBaseUrl or siteUrl stack output)"
    failures=$((failures + 1))
  else
    check "API answers $api_base/health" curl -fsS --max-time 10 "$api_base/health"
    check "site answers $site_url" curl -fsS --max-time 10 "$site_url"
  fi
fi

if (( failures > 0 )); then
  echo "$failures check(s) failed"
  exit 1
fi
echo "everything is set up"

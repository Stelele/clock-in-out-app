#!/usr/bin/env bash
# Shared by bootstrap.sh and verify.sh. Source it; don't run it.

INFRA_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
REPO="Stelele/clock-in-out-app"
SITE_BUILD_REPO="Stelele/clock-in-out-site-build"
PROJECT="clock-in-out-app"

# Repository secrets the workflows may reference; verify.sh checks each exists.
# Everything else (DigitalOcean token, deploy keys, signing key, admin passwords)
# lives in the Pulumi ESC environment, not in GitHub.
GH_SECRETS=(PULUMI_ACCESS_TOKEN)

# The fully qualified stack (<org>/clock-in-out-app/prod): $PULUMI_STACK, else the repo variable.
stack_name() {
  if [[ -n "${PULUMI_STACK:-}" ]]; then
    echo "$PULUMI_STACK"
  else
    gh variable get PULUMI_STACK --repo "$REPO" 2>/dev/null || true
  fi
}

# The fully qualified ESC environment, same lookup as the stack.
env_name() {
  if [[ -n "${PULUMI_ENV:-}" ]]; then
    echo "$PULUMI_ENV"
  else
    gh variable get PULUMI_ENV --repo "$REPO" 2>/dev/null || true
  fi
}

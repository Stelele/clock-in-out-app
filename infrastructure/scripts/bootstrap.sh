#!/usr/bin/env bash
# One-time setup for the clock-in-out-app prod stack as one rerunnable chain. Each step skips
# work that already exists, so rerunning after a failure is safe. Ends with verify.sh.
#
# Needs: gh (logged in as the repo owner with admin on the repo), pulumi (logged in),
# ssh-keygen, openssl, and ssh access to the droplet once you install the printed key.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

step() { echo; echo "── $*"; }

prompt_secret() { # prompt_secret <env var name> <prompt>
  local var="$1" prompt="$2" value
  if [[ -n "${!var:-}" ]]; then
    printf '%s' "${!var}"
    return
  fi
  while true; do
    echo -n "$prompt: " > /dev/tty
    read -rs value < /dev/tty
    echo > /dev/tty
    [[ -n "$value" ]] && { printf '%s' "$value"; return; }
    echo "value cannot be empty" > /dev/tty
  done
}

yaml_value() { # yaml_value <key-suffix> from Pulumi.prod.yaml
  sed -n "s/^[[:space:]]*clock-in-out-app:$1:[[:space:]]*//p" "$INFRA_DIR/Pulumi.prod.yaml" |
    head -n1 | tr -d "\"'" | sed 's/[[:space:]]*$//'
}

step "1. Build repo $SITE_BUILD_REPO"
if gh repo view "$SITE_BUILD_REPO" > /dev/null 2>&1; then
  echo "exists"
else
  gh repo create "$SITE_BUILD_REPO" --public --description "Generated clock-in-out site, served by DO App Platform"
  seed="$(mktemp -d)"
  git -C "$seed" init -q -b main
  echo '<!doctype html><title>Clock In</title><p>Clock-in site placeholder.</p>' > "$seed/index.html"
  git -C "$seed" add -A
  git -C "$seed" -c user.name=clock-in-deploy -c user.email=noreply@github.com commit -qm "seed placeholder site"
  git -C "$seed" push -q "https://github.com/$SITE_BUILD_REPO.git" main
  rm -rf "$seed"
fi
if [[ "$(gh repo view "$SITE_BUILD_REPO" --json visibility --jq .visibility)" == PUBLIC ]]; then
  echo "public"
else
  echo "make it public, then run this again: gh repo edit $SITE_BUILD_REPO --visibility public --accept-visibility-change-consequences" >&2
  exit 1
fi

step "2. SSH keys: the droplet's deploy key, and a write deploy key on the build repo"
key="$HOME/.ssh/clock-in-deploy"
[[ -f "$key" ]] && echo "exists: $key" || ssh-keygen -q -t ed25519 -N "" -C clock-in-deploy -f "$key"
site_key="$HOME/.ssh/clock-in-site-build"
[[ -f "$site_key" ]] && echo "exists: $site_key" || ssh-keygen -q -t ed25519 -N "" -C clock-in-site-build -f "$site_key"
if gh repo deploy-key list --repo "$SITE_BUILD_REPO" --json title --jq '.[].title' | grep -qx clock-in-deploy; then
  echo "build repo deploy key exists"
else
  gh repo deploy-key add "$site_key.pub" --repo "$SITE_BUILD_REPO" --title clock-in-deploy --allow-write
fi

step "3. Authorize the deploy key on the droplet"
droplet_host="$(yaml_value dropletHost)"
droplet_host="${droplet_host:-165.232.33.196}"
droplet_user="$(yaml_value dropletUser)"
droplet_user="${droplet_user:-root}"
echo "Add this public key to ~/.ssh/authorized_keys for $droplet_user on $droplet_host:"
cat "$key.pub"
until ssh -i "$key" -o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=accept-new \
    "$droplet_user@$droplet_host" true; do
  read -rp "Press Enter once the key is installed (Ctrl-C to abort): " _ < /dev/tty
done
echo "ssh ok"

step "4. Pulumi stack and ESC environment"
STACK="${PULUMI_STACK:-${PULUMI_ORG:-giftmugweni-gmail-com-org}/$PROJECT/prod}"
org="${STACK%%/*}"
ESC="${PULUMI_ENV:-$org/$PROJECT/prod}"

if pulumi env get "$ESC" > /dev/null 2>&1; then
  echo "ESC exists: $ESC"
else
  pulumi env init "$ESC"
fi

if pulumi stack select "$STACK" --cwd "$INFRA_DIR" > /dev/null 2>&1; then
  echo "stack exists: $STACK"
else
  pulumi stack init "$STACK" --cwd "$INFRA_DIR"
fi

has_esc() { pulumi env get "$ESC" "$1" > /dev/null 2>&1; }
set_esc_from() { # set_esc_from <path> <command...>; the value goes through stdin, never argv.
  local path="$1"; shift
  if has_esc "$path"; then
    echo "exists: $path"
    return
  fi
  local value
  value="$("$@")"
  if [[ -z "$value" ]]; then
    echo "refusing to set empty value: $path" >&2
    exit 1
  fi
  printf '%s' "$value" | pulumi env set "$ESC" "$path" --secret --string -f - > /dev/null
  echo "set: $path"
}

new_signing_key() { openssl rand -base64 48 | tr -d '\n'; }

set_esc_from "values.environmentVariables.DIGITALOCEAN_TOKEN" \
  prompt_secret DIGITALOCEAN_TOKEN "DigitalOcean API token (write access)"
set_esc_from "values.environmentVariables.SITE_BUILD_DEPLOY_KEY" \
  cat "$site_key"
set_esc_from 'values.pulumiConfig["clock-in-out-app:deploySshPrivateKey"]' \
  cat "$key"
set_esc_from 'values.pulumiConfig["clock-in-out-app:authSigningKey"]' \
  new_signing_key
set_esc_from 'values.pulumiConfig["clock-in-out-app:headPassword"]' \
  prompt_secret HEAD_PASSWORD "Head admin password"
set_esc_from 'values.pulumiConfig["clock-in-out-app:deputyPassword"]' \
  prompt_secret DEPUTY_PASSWORD "Deputy admin password"

step "5. GitHub repository variables and Pulumi token"
gh variable set PULUMI_STACK --repo "$REPO" --body "$STACK"
gh variable set PULUMI_ENV --repo "$REPO" --body "$ESC"

secrets="$(gh secret list --repo "$REPO" --json name --jq '.[].name')"
if grep -qx PULUMI_ACCESS_TOKEN <<< "$secrets"; then
  echo "exists: GitHub secret PULUMI_ACCESS_TOKEN"
else
  token="$(prompt_secret PULUMI_ACCESS_TOKEN "Pulumi access token for CI")"
  printf '%s' "$token" | gh secret set PULUMI_ACCESS_TOKEN --repo "$REPO"
  echo "set: GitHub secret PULUMI_ACCESS_TOKEN"
fi

step "6. Verify"
PULUMI_STACK="$STACK" PULUMI_ENV="$ESC" bash "$(dirname "${BASH_SOURCE[0]}")/verify.sh" --pre-deploy

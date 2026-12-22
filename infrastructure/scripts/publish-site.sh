#!/usr/bin/env bash
# Builds the static site and pushes it to the build repo App Platform
# serves. Run from the repo root by deploy.yml's frontend job.
#
# Env: API_BASE_URL (the deployed API origin, baked into the build),
#      SHA (the deployed commit), SITE_REPO (clone URL of the build repo),
#      WORK_DIR (scratch directory).
set -euo pipefail

: "${API_BASE_URL:?API_BASE_URL is required}" "${SHA:?SHA is required}" "${SITE_REPO:?SITE_REPO is required}" "${WORK_DIR:?WORK_DIR is required}"

NUXT_PUBLIC_API_BASE_URL="$API_BASE_URL" pnpm --dir frontend generate

site="$WORK_DIR/site-build"
rm -rf "$site"
git clone --quiet --depth 1 "$SITE_REPO" "$site"

# Replace everything, so a page deleted from the site disappears from the build repo too.
git -C "$site" rm -rq --ignore-unmatch .
cp -R frontend/.output/public/. "$site/"
git -C "$site" add -A

if git -C "$site" diff --cached --quiet; then
  echo "site unchanged at ${SHA:0:7}: nothing to publish"
  exit 0
fi

git -C "$site" -c user.name=clock-in-deploy -c user.email=noreply@github.com commit --quiet -m "deploy ${SHA}"
git -C "$site" push --quiet origin HEAD:main
echo "published the site for ${SHA:0:7}"

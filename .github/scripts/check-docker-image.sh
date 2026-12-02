#!/usr/bin/env bash
# Checks a running VirtualBar Docker image (#185): that it started, migrated and seeded its database, and serves the
# React app, a deep link, the API and an upload written as the image's non-root user.
#
# The CI's "Docker image" job runs it against the image it built; it also works against `docker compose up`.
#
# Usage: check-docker-image.sh [base-url]   (default http://localhost:8080)
set -euo pipefail

base="${1:-http://localhost:8080}"
photo="$(cd "$(dirname "$0")/../.." && pwd)/VirtualBar.Web/public/bg-room.png"

pass() { echo "ok: $1"; }
fail() { echo "FAIL: $1" >&2; exit 1; }

# Startup migrates and seeds the database before the app answers.
for attempt in $(seq 1 60); do
  if curl -sf -o /dev/null "$base/"; then
    pass "the app answers (attempt $attempt)"
    break
  fi
  [ "$attempt" = 60 ] && fail "the app did not answer at $base"
  sleep 3
done

page_of() { curl -sf "$base$1" | grep -q '<div id="root">'; }
status_of() { curl -s -o /dev/null -w '%{http_code}' "$@"; }

page_of / || fail "/ does not serve the React app"
pass "/ serves the React app"

page_of /catalog || fail "the deep link /catalog does not serve the React app"
pass "the deep link /catalog serves the React app"

[ "$(status_of "$base/api/nothing-here")" = 404 ] || fail "an unknown API route does not answer 404"
pass "an unknown API route answers 404"

curl -sf "$base/api/products?search=lagavulin" | grep -q 'Lagavulin' || fail "the seeded catalog has no Lagavulin"
pass "the API answers from the seeded catalog"

# A collector, a bottle and its photo: the photo is written into wwwroot/uploads by the non-root user.
email="docker-check-$(date +%s)@example.com"
token="$(curl -sf -X POST "$base/api/auth/register" -H 'Content-Type: application/json' \
  -d "{\"email\":\"$email\",\"password\":\"Docker-Check1\",\"displayName\":\"Docker Check\"}" | jq -r '.token')"
[ -n "$token" ] && [ "$token" != null ] || fail "register gave no token (is Identity:RequireConfirmedEmail off?)"
pass "a collector registers"

bottle="$(curl -sf -X POST "$base/api/bottles" -H "Authorization: Bearer $token" -H 'Content-Type: application/json' \
  -d '{"name":"Docker Check Malt","category":"Whisky","condition":"Sealed"}' | jq -r '.id')"
image="$(curl -sf -X POST "$base/api/bottles/$bottle/images" -H "Authorization: Bearer $token" \
  -F "file=@$photo;type=image/png" | jq -r '.url')"
[ "$(status_of "$base$image")" = 200 ] || fail "the uploaded photo $image is not served"
pass "an uploaded photo is saved and served ($image)"

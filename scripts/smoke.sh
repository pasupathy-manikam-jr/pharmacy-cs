#!/usr/bin/env bash
# End-to-end login check with curl: GET the login page, POST the demo credentials with the XSRF token,
# then GET the dashboard and expect component "Dashboard".
# Usage: scripts/smoke.sh https://ui.staging.oriclabdev.com/pharmacy-cs [email] [password]
set -euo pipefail
base="${1:?base URL}"; email="${2:-owner@pharmacy.test}"; password="${3:-Zx123456}"
jar="$(mktemp)"; trap 'rm -f "$jar"' EXIT

login_status=$(curl -s -o /dev/null -w '%{http_code}' -c "$jar" -b "$jar" "$base/login")
echo "GET  /login     -> $login_status"
token=$(awk '$6 == "XSRF-TOKEN" { print $7 }' "$jar" | python3 -c 'import sys, urllib.parse; print(urllib.parse.unquote(sys.stdin.read().strip()))')
[ -n "$token" ] || { echo "no XSRF-TOKEN cookie"; exit 1; }

post=$(curl -s -o /dev/null -w '%{http_code} %{redirect_url}' -c "$jar" -b "$jar" -X POST "$base/login" \
  -H 'Content-Type: application/json' -H 'X-Inertia: true' -H "X-XSRF-TOKEN: $token" -H "Referer: $base/login" \
  --data "{\"email\":\"$email\",\"password\":\"$password\",\"remember\":false}")
echo "POST /login     -> $post"

# A first (non-Inertia) load, as a browser does: the page object is embedded as JSON in the HTML.
dash=$(curl -s -w '\n%{http_code}' -c "$jar" -b "$jar" "$base/dashboard")
code=$(tail -n1 <<<"$dash")
component=$(sed '$d' <<<"$dash" | python3 -c '
import sys, json, re
m = re.search(r"<script data-page=\"app\" type=\"application/json\">(.*?)</script>", sys.stdin.read(), re.S)
page = json.loads(m.group(1)) if m else {}
print(page.get("component", ""), (page.get("props", {}).get("auth") or {}).get("user", {}).get("email", ""))
' 2>/dev/null || true)
echo "GET  /dashboard -> $code component/user=$component"
[ "$code" = 200 ] && [ "${component%% *}" = Dashboard ]

#!/usr/bin/env bash
# Super Malaab — puts the API-Football key on the live server (results, live scores, tables after FotMob closed its API).
# The owner runs it and pastes the key himself; it is never shown on screen or stored anywhere else.
#   bash <(curl -fsSL https://raw.githubusercontent.com/MBSharaf/super-app/main/tools/vps-set-football.sh)
set -euo pipefail
[ "$(id -u)" = 0 ] || { echo "Run as root"; exit 1; }
ENV=/etc/supermalaab/app.env

read -r -s -p "API-Football key (dashboard.api-football.com → Account; hidden while you paste): " KEY; echo
[ -n "$KEY" ] || { echo "No key given."; exit 1; }

echo "Checking the key with API-Football…"
STATUS="$(curl -s -m 20 -H "x-apisports-key: $KEY" https://v3.football.api-sports.io/status)"
python3 - "$STATUS" <<'PY'
import json, sys
d = json.loads(sys.argv[1] or "{}")
if d.get("errors"):
    print("The key was refused:", d["errors"]); sys.exit(1)
r = d.get("response") or {}
sub, req = r.get("subscription") or {}, r.get("requests") or {}
print(f"OK. Plan: {sub.get('plan')} (active: {sub.get('active')}), calls today: {req.get('current')} of {req.get('limit_day')}")
PY

tmp="$(mktemp)"
grep -v "^FOOTBALL__APIFOOTBALL__KEY=" "$ENV" > "$tmp" || true
printf 'FOOTBALL__APIFOOTBALL__KEY=%s\n' "$KEY" >> "$tmp"
cat "$tmp" > "$ENV"; rm -f "$tmp"
chmod 600 "$ENV"
unset KEY STATUS
systemctl restart supermalaab
echo "Saved. Tell Claude the key is in."

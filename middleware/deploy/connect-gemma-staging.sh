#!/usr/bin/env bash
set -euo pipefail
[[ $EUID == 0 ]] || { echo 'Run with sudo on MI'; exit 1; }
service=jarvis-gateway@staging
config=/etc/jarvis/staging.env
url=http://100.116.133.36:11434
model=gemma4:e2b-it-q4_K_M
api=https://127.0.0.1:5187/api/v1/projects/deployment-smoke
tls=/etc/jarvis/tls
systemctl is-active --quiet "$service"
systemctl show "$service" -p EnvironmentFiles --value | grep -Fq "$config "
curl -fsS --max-time 10 "$url/api/tags" | python3 -c '
import sys,json
sys.exit(not any(m["name"]==sys.argv[1] and m["digest"].startswith("b37049369adf") for m in json.load(sys.stdin)["models"]))' "$model"
gateway() {
    curl -fsS --max-time 150 --cacert "$tls/staging-server.pem" --cert "$tls/staging-smoke.pem" --key "$tls/staging-smoke.key" "$@"
}
gateway "$api/health" >/dev/null
umask 077
backup=$(mktemp "$config.before-gemma.XXXXXXXX")
cp -p "$config" "$backup"
echo "Backup: $backup"
candidate=$(mktemp "$config.tmp.XXXXXXXX")
trap 'rm -f "$candidate"' EXIT
cp -p "$config" "$candidate"
sed -E '/^[[:space:]]*JARVIS_(MODEL_URLS|TEXT_MODEL|MODEL_CONCURRENCY|DEMO_MODE)[[:space:]]*=/d' "$config" > "$candidate"
cat >> "$candidate" <<ENV

JARVIS_MODEL_URLS=$url
JARVIS_TEXT_MODEL=$model
JARVIS_MODEL_CONCURRENCY=1
JARVIS_DEMO_MODE=0
ENV
rollback() {
    trap - ERR INT TERM
    echo 'Gateway validation failed. Restoring staging settings.' >&2
    cp -p "$backup" "$candidate"
    mv -f "$candidate" "$config"
    systemctl restart "$service"
    gateway --retry 8 --retry-connrefused --retry-delay 1 "$api/health" >/dev/null
    echo 'Previous gateway health check passed.'
    exit 1
}
trap rollback ERR INT TERM
mv -f "$candidate" "$config"
systemctl restart "$service"
gateway --retry 10 --retry-connrefused --retry-delay 1 "$api/health" | python3 -c '
import sys,json
h=json.load(sys.stdin)
sys.exit(h["status"]!="ok" or h["model"]!=sys.argv[1])' "$model"
gateway --json '{"message":"Reply with OK only."}' "$api/chat" | python3 -c '
import sys,json
r=json.load(sys.stdin)
print("Chat:",r["answer"][:100])
sys.exit(r.get("provider")!="ollama" or r["answer"].strip().upper().rstrip(".!")!="OK")'
trap - ERR INT TERM
echo 'Gemma staging health and chat passed.'
gateway --json '{"objective":"Request approval for demo.submit with summary Staging check. Return only the approval JSON proposal. Do not execute."}' "$api/agent/tasks" | python3 -c '
import sys,json
t=json.load(sys.stdin)
print("Agent status:", t["status"], "Task:", t["id"])
if t["status"]!="awaiting_approval": sys.exit("Approval test inconclusive. Gemma remains enabled.")'

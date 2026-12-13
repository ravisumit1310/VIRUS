#!/usr/bin/env bash
set -euo pipefail

usage() { echo "Usage: jarvis-release.sh stage|deploy TARGET SHA ARCHIVE | rollback TARGET | current TARGET" >&2; exit 2; }
fail() { echo "Release error: $*" >&2; exit 1; }
[[ $# -ge 2 ]] || usage
action=$1
target=$2
[[ $target == staging || $target == production ]] || fail "target must be staging or production"
config_dir=${JARVIS_DEPLOY_CONFIG_DIR:-/etc/jarvis}
config_file="$config_dir/deploy-$target.env"
[[ -f $config_file ]] || fail "missing $config_file"
# This file is VM-owned; never supply its contents from a CI artifact.
source "$config_file"
: "${JARVIS_RELEASE_ROOT:?}"
: "${JARVIS_SERVICE:?}"
: "${JARVIS_SMOKE_URL:?}"
: "${JARVIS_SMOKE_PROJECT:?}"
: "${JARVIS_SMOKE_CA:?}"
: "${JARVIS_SMOKE_CERT:?}"
: "${JARVIS_SMOKE_KEY:?}"
root=${JARVIS_RELEASE_ROOT%/}
[[ $root == /* && $root != / ]] || fail "release root must be an absolute path"
[[ $JARVIS_SERVICE =~ ^[a-zA-Z0-9@._-]+$ ]] || fail "invalid service name"
[[ $JARVIS_SMOKE_PROJECT =~ ^[a-zA-Z0-9_-]{1,64}$ ]] || fail "invalid smoke project"
require_worker=${JARVIS_SMOKE_REQUIRE_WORKER:-1}
[[ $require_worker == 0 || $require_worker == 1 ]] || fail "JARVIS_SMOKE_REQUIRE_WORKER must be 0 or 1"

release_sha() {
    local path
    path=$(readlink "$root/$1" 2>/dev/null || true)
    [[ $path == "$root/releases/"* && -d $path ]] || return 1
    basename "$path"
}

activate() {
    local link="$root/.current-$$"
    ln -s "$1" "$link"
    python3 - "$link" "$root/current" <<'PY'
import os, sys
os.replace(sys.argv[1], sys.argv[2])
PY
}

smoke() {
    local base=${JARVIS_SMOKE_URL%/}
    local route="$base/api/v1/projects/$JARVIS_SMOKE_PROJECT"
    local health='' answer
    for _ in {1..20}; do
        health=$(curl --fail --silent --show-error --max-time 3 --cacert "$JARVIS_SMOKE_CA" --cert "$JARVIS_SMOKE_CERT" --key "$JARVIS_SMOKE_KEY" "$route/health") && break
        sleep 1
    done
    [[ -n $health ]] || return 1
    python3 -c 'import json,sys; data=json.load(sys.stdin); assert data["status"] == "ok"; assert sys.argv[1] == "0" or data["modelPool"]["available"] > 0' "$require_worker" <<< "$health" || return 1
    answer=$(curl --fail --silent --show-error --max-time 130 --cacert "$JARVIS_SMOKE_CA" --cert "$JARVIS_SMOKE_CERT" --key "$JARVIS_SMOKE_KEY" -H 'Content-Type: application/json' -d '{"message":"Reply with a short readiness confirmation."}' "$route/chat") || return 1
    python3 -c 'import json,sys; assert json.load(sys.stdin)["answer"]' <<< "$answer"
}

case $action in
    current)
        [[ $# -eq 2 ]] || usage
        release_sha current
        ;;
    stage|deploy)
        [[ $# -eq 4 ]] || usage
        sha=$3
        archive=$4
        [[ $sha =~ ^([0-9a-f]{40}|[0-9a-f]{64})$ ]] || fail "invalid commit SHA"
        [[ -f $archive && -f $archive.sha256 ]] || fail "release archive or checksum missing"
        expected=$(cat "$archive.sha256")
        [[ $expected =~ ^[0-9a-f]{64}$ ]] || fail "invalid archive checksum"
        actual=$(openssl dgst -sha256 -r "$archive" | awk '{print $1}')
        [[ $actual == "$expected" ]] || fail "archive checksum mismatch"
        python3 - "$archive" <<'PY' || fail "unsafe release archive"
import pathlib
import sys
import tarfile

with tarfile.open(sys.argv[1], "r:gz") as release:
    for member in release:
        path = pathlib.PurePosixPath(member.name)
        if (path.is_absolute() or ".." in path.parts
                or not path.parts or path.parts[0] not in {"gateway", "mcp"}
                or not (member.isfile() or member.isdir())):
            sys.exit(f"Unsafe archive member: {member.name}")
PY
        mkdir -p "$root/releases"
        release="$root/releases/$sha"
        if [[ -d $release ]]; then
            [[ -f $release/.artifact.sha256 && $(cat "$release/.artifact.sha256") == "$expected" ]] || fail "same commit has a different release artifact"
        else
            incoming=$(mktemp -d "$root/releases/.incoming.XXXXXX")
            tar -xzf "$archive" -C "$incoming" --no-same-owner --no-same-permissions
            [[ -f $incoming/gateway/Jarvis.Middleware.dll && -f $incoming/mcp/Jarvis.Mcp.dll ]] || fail "archive is missing gateway or MCP"
            printf '%s\n' "$expected" > "$incoming/.artifact.sha256"
            chmod 0755 "$incoming"
            mv "$incoming" "$release"
        fi
        if [[ $action == stage ]]; then
            echo "STAGED_SHA=$sha"
            exit 0
        fi
        old=$(readlink "$root/current" 2>/dev/null || true)
        [[ -z $old || $old == "$root/releases/"* ]] || fail "current release points outside release root"
        activate "$release"
        if systemctl restart "$JARVIS_SERVICE" && smoke; then
            if [[ -n $old && $old != "$release" ]]; then
                ln -s "$old" "$root/.previous-$$"
                python3 - "$root/.previous-$$" "$root/previous" <<'PY'
import os, sys
os.replace(sys.argv[1], sys.argv[2])
PY
            fi
            echo "ACTIVE_SHA=$sha"
        else
            echo "New release failed its smoke check" >&2
            if [[ -n $old ]]; then
                activate "$old"
                if systemctl restart "$JARVIS_SERVICE" && smoke; then
                    echo "ROLLBACK_SHA=$(basename "$old")"
                else
                    echo "Rollback also failed; inspect the service now" >&2
                fi
            fi
            exit 42
        fi
        ;;
    rollback)
        [[ $# -eq 2 ]] || usage
        old=$(readlink "$root/current" 2>/dev/null || true)
        previous=$(readlink "$root/previous" 2>/dev/null || true)
        [[ $previous == "$root/releases/"* && -d $previous ]] || fail "no previous working release"
        activate "$previous"
        if systemctl restart "$JARVIS_SERVICE" && smoke; then
            echo "ROLLBACK_SHA=$(basename "$previous")"
        else
            [[ -z $old ]] || activate "$old"
            systemctl restart "$JARVIS_SERVICE" || true
            fail "previous release failed its smoke check"
        fi
        ;;
    *) usage ;;
esac

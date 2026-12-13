#!/usr/bin/env bash
set -euo pipefail

[[ $EUID -eq 0 && $# -eq 1 && -d $1/middleware/deploy ]] || {
    echo 'Usage: sudo bash bootstrap-staging.sh /path/to/VIRUS' >&2
    exit 2
}
repo=$1
for tool in dotnet python3 curl openssl tar systemctl visudo; do
    command -v "$tool" >/dev/null || { echo "Missing $tool" >&2; exit 1; }
done
dotnet --list-runtimes | grep -q '^Microsoft.AspNetCore.App 10\.' || {
    echo 'Install aspnetcore-runtime-10.0 first' >&2
    exit 1
}

id -u jarvis >/dev/null 2>&1 || useradd --system --home-dir /var/lib/jarvis --shell /usr/sbin/nologin jarvis
id -u virus-deploy >/dev/null 2>&1 || useradd --create-home --shell /bin/bash virus-deploy
install -d -o jarvis -g jarvis -m 0750 /var/lib/jarvis/staging
install -d -o root -g root -m 0755 /opt/jarvis/staging/releases /etc/jarvis
install -d -o root -g jarvis -m 0750 /etc/jarvis/tls
install -d -o virus-deploy -g virus-deploy -m 0700 /home/virus-deploy/jarvis-inbox /home/virus-deploy/.ssh

install -o root -g root -m 0750 "$repo/middleware/deploy/jarvis-release.sh" /usr/local/sbin/jarvis-release
install -o root -g root -m 0644 "$repo/middleware/deploy/jarvis-gateway@.service" /etc/systemd/system/jarvis-gateway@.service
if [[ ! -e /etc/jarvis/staging.env ]]; then
    sed 's|^JARVIS_MODEL_URLS=.*|JARVIS_MODEL_URLS=|' "$repo/middleware/deploy/staging.env.example" > /etc/jarvis/staging.env
fi
chown root:jarvis /etc/jarvis/staging.env
chmod 0640 /etc/jarvis/staging.env
if [[ ! -e /etc/jarvis/deploy-staging.env ]]; then
    install -o root -g root -m 0600 "$repo/middleware/deploy/deploy-staging.env.example" /etc/jarvis/deploy-staging.env
fi

tls=/etc/jarvis/tls
for name in staging-server staging-smoke; do
    if { [[ -e $tls/$name.pem ]] && [[ ! -e $tls/$name.key ]]; } ||
       { [[ -e $tls/$name.key ]] && [[ ! -e $tls/$name.pem ]]; }; then
        echo "Incomplete certificate pair: $name" >&2
        exit 1
    fi
done
if [[ ! -e $tls/staging-server.pem ]]; then
    openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj /CN=localhost \
        -addext 'subjectAltName=IP:127.0.0.1' \
        -keyout "$tls/staging-server.key" -out "$tls/staging-server.pem" >/dev/null 2>&1
fi
if [[ ! -e $tls/staging-smoke.pem ]]; then
    openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj /CN=deployment-smoke \
        -addext 'extendedKeyUsage=clientAuth' \
        -keyout "$tls/staging-smoke.key" -out "$tls/staging-smoke.pem" >/dev/null 2>&1
fi
chown root:jarvis "$tls/staging-server.key"
chmod 0640 "$tls/staging-server.key"
chmod 0600 "$tls/staging-smoke.key"

sudoers=$(mktemp)
trap 'rm -f "$sudoers"' EXIT
cat > "$sudoers" <<'SUDOERS'
virus-deploy ALL=(root) NOPASSWD: /usr/local/sbin/jarvis-release deploy staging *
virus-deploy ALL=(root) NOPASSWD: /usr/local/sbin/jarvis-release rollback staging
SUDOERS
visudo -cf "$sudoers" >/dev/null
install -o root -g root -m 0440 "$sudoers" /etc/sudoers.d/virus-deploy
systemctl daemon-reload
systemctl enable jarvis-gateway@staging >/dev/null
echo 'Staging VM files are ready. The service was enabled but not started; stage and approve the first release before deployment.'

#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
[[ $EUID == 0 ]]
tailscale ip -4
timeout 6 bash -c 'exec 3<>/dev/tcp/100.110.80.26/5187' || { echo 'MI route unavailable'; exit 1; }
[[ $(ssh-keygen -lf ci.pub | awk '{print $2}') == SHA256:CaCy4rNvWFjkEAQ9m7D5wTrGl3/REvxI9k72Shel+LE ]]
if ! command -v haproxy >/dev/null; then
    apt-get install -y haproxy
    systemctl disable --now haproxy
fi
install -d -m 755 /etc/jarvis-edge
if [[ ! -e /etc/jarvis-edge/edge.env ]]; then
    install -m 644 edge.env.example /etc/jarvis-edge/edge.env
fi
install -m 644 haproxy.cfg /etc/jarvis-edge/template.cfg
install -m 755 edge-release /usr/local/sbin/jarvis-edge-release
install -m 644 jarvis-edge.service /etc/systemd/system/
systemctl daemon-reload
systemctl enable jarvis-edge
if ! id jarvis-edge-ci >/dev/null 2>&1; then
    useradd -m -s /bin/bash jarvis-edge-ci
    touch /etc/jarvis-edge/managed-user
fi
[[ -e /etc/jarvis-edge/managed-user ]]
install -d -m 755 -o root -g root /home/jarvis-edge-ci/.ssh
printf 'from="100.64.0.0/10",restrict,command="sudo -n /usr/local/sbin/jarvis-edge-release" %s\n' "$(awk 'NR==1 {print $1,$2}' ci.pub)" > /home/jarvis-edge-ci/.ssh/authorized_keys
chmod 644 /home/jarvis-edge-ci/.ssh/authorized_keys
echo 'jarvis-edge-ci ALL=(root) NOPASSWD: /usr/local/sbin/jarvis-edge-release ""' > /etc/sudoers.d/jarvis-edge-ci
chmod 440 /etc/sudoers.d/jarvis-edge-ci
visudo -cf /etc/sudoers.d/jarvis-edge-ci
{ printf '%s %s\n' "$(cat release.sha)" "$(sha256sum haproxy.cfg | cut -d' ' -f1)"; cat haproxy.cfg; } | /usr/local/sbin/jarvis-edge-release

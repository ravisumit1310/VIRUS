# JARVIS edge on the always-on HA VM

The HA VM is `cloudonfire-sumit` (Ubuntu 24.04). It already runs Nginx for
`aptitutor.in` and `profile.aptitutor.in` on ports 80 and 443. This first edge
configuration uses HAProxy on port 8443, so it does not change those sites.

```text
Client --TLS with project device certificate--> HAProxy TCP :8443
       --raw TLS over Tailscale--> MI :5187 --raw TCP--> gateway :5187
       --> Lenovo Ollama / PostgreSQL (later)
```

HAProxy does not terminate TLS or inspect HTTP. The MI gateway continues to
verify the client's certificate and project authorization. It also applies
per-project concurrency limits. HAProxy has a connection limit and TCP health
check. With one MI gateway, it is an ingress router, not failover; add a second
gateway only after its device database, configuration, and state are shared.
Any future external AI provider call must originate from MI. The edge has no
model, database, provider credential, or direct connection to Lenovo.

## Prerequisites before opening port 8443

1. Install Tailscale on the HA VM and join the same tailnet as MI. Add a narrow
   tailnet grant: HA VM to MI TCP 5187. Give the HA VM no Lenovo or database
   access. On Ubuntu 24.04, `sudo bash bootstrap-ha-tailscale.sh` installs the
   official Tailscale package without joining the tailnet. After the `tag:edge`
   owner and grant are saved, run `sudo tailscale up --advertise-tags=tag:edge`
   on HA and complete its browser sign-in.
2. On MI, keep Kestrel bound to `127.0.0.1:5187` and expose its raw TCP port
   to the tailnet with `sudo tailscale serve --bg --tcp=5187
   tcp://127.0.0.1:5187`. Confirm the Serve status and the HA-to-MI route.
3. The current MI HTTPS certificate is for `127.0.0.1` only. Issue a gateway
   certificate with `jarvis.aptitutor.in` in its SAN and arrange renewal on MI.
   The client must trust its issuer. Keep the certificate private key on MI.
   The approved project device certificates remain separate.
4. Create a DNS A record for `jarvis.aptitutor.in` that points to the HA VM's
   public IP. Do not direct clients to the new port until the certificate and
   end-to-end test pass.

## Install and validate on the HA VM

After prerequisites are ready, install Ubuntu's `haproxy` package and copy the
three files in this directory to these locations:

```text
haproxy.cfg                     -> /etc/haproxy/haproxy.cfg
edge.env.example                -> /etc/jarvis-edge/edge.env
haproxy.service.override.example -> /etc/systemd/system/haproxy.service.d/jarvis-edge.conf
```

Set the live environment file to root ownership and mode `0644`. Before
restarting HAProxy, validate the exact environment and config it will use:

```sh
sudo sh -c 'set -a; . /etc/jarvis-edge/edge.env; exec /usr/sbin/haproxy -c -f /etc/haproxy/haproxy.cfg'
sudo systemctl daemon-reload
sudo systemctl restart haproxy
sudo systemctl is-active haproxy
```

Open TCP 8443 on the HA VM only after HAProxy is healthy. From a device with an
approved project certificate, test the full HTTPS health and chat routes with
normal server certificate validation. Check that a device without approval is
rejected. HAProxy's TCP check proves that the port accepts connections; the
gateway's health and chat checks prove application readiness.

## Later move to port 443

Port 443 is already used by Nginx. A separate, reviewed migration can put a
TCP SNI router in front of both the existing websites and JARVIS. It must keep
TLS pass-through for `jarvis.aptitutor.in` so the gateway receives the real
client certificate. Test the old sites and rollback path before changing 443.

## Deployment pipeline after the test

The main workflow now checks HAProxy syntax on Ubuntu 24.04 and uploads the edge
configuration as a commit-named artifact. After the private route, certificate,
DNS, and scoped CI access are ready, add an HA deployment job that downloads
that artifact, checks syntax on HA, installs it atomically, reloads HAProxy, and
tests the route. Keep the previous config for rollback. Give the CI Tailscale
identity access only to HA SSH. The existing gateway deploy job continues to
target MI; Lenovo has no service source or deployment path in this repository.

# JARVIS edge on the always-on HA VM

The HA VM is `cloudonfire-sumit` (Ubuntu 24.04). It already runs Nginx for
`aptitutor.in` and `profile.aptitutor.in` on ports 80 and 443. This first edge
configuration uses HAProxy on loopback port 8443, so it does not change those sites.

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

## Staging installation

Join HA as tag:edge. Verify the restricted MI route first. Keep port 8443 on
loopback until public TLS, DNS and device validation are ready. Do not replace
Nginx. The initial path uses the existing staging certificate.

On HA place the verified staging CI public key in ci.pub and the checked-out
40-character commit ID in release.sha alongside the installer. Run
`sudo bash install-edge.sh`. The installer checks the route and key fingerprint,
installs Ubuntu HAProxy and enables jarvis-edge.service. It uses a dedicated
SSH account with a forced command. The key is shared with staging MI.
The local template fixes destinations. CI can change numeric connection
limits and timeouts. Review and install topology changes locally.

## GitHub Actions

Grant tag:ci TCP 22 to tag:edge only for SSH deployment. Set JARVIS_EDGE_HOST
to HA's Tailscale IPv4 and JARVIS_EDGE_KNOWN_HOSTS to the verified SSH host
key line for that address. Set JARVIS_AUTO_EDGE=true after provisioning.
Keep JARVIS_AUTO_STAGING=true. A main push runs deploy_edge after MI success.
Check the GitHub logs and systemctl status jarvis-edge. The release command
checks the file digest and syntax, reloads and compares backend and proxy
certificates. It restores the last config on a failed probe. For manual recovery
run `sudo /usr/local/sbin/jarvis-edge-release rollback`. The MI rollback
workflow operates independently. Certificate comparison does not validate
the public hostname or prove application access.

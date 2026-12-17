# JARVIS CI/CD and VM deployment

This repository has [build/deploy](../../.github/workflows/pipeline.yml) and [rollback](../../.github/workflows/rollback.yml) workflows. Automatic staging deployment requires the GitHub variables, Tailscale identity, SSH access, and VM files below.

## Where each component runs

| Component | Target | Deployment source |
|---|---|---|
| .NET 10 gateway, `Ai_Flow` library | Ubuntu controller VM | `gateway/` in the release archive; `jarvis-gateway@staging` or `@production` systemd service |
| .NET MCP tool host | Ubuntu controller VM | `mcp/` in the same release; the gateway launches it through stdio |
| HAProxy edge configuration | Always-on HA VM | `jarvis-edge-<commit>` artifact. CI deploys haproxy.cfg to the private staging listener after MI passes |
| Task/device database | Ubuntu controller VM | SQLite file outside releases today; PostgreSQL integration is still pending |
| Supertonic TTS | Ubuntu controller VM | Existing installation is separate; its REST API and service are not in this repository yet |
| Gemma 4 / Ollama, optional STT | Physical model host | Configure private endpoints in the Ubuntu VM environment file; this repository does not deploy Ollama, weights, or STT |
| Phone/Mac client | Client device | No client app is in this repository yet |

The GitHub runner reaches the MI and HA deployment SSH endpoints through Tailscale. The model host address can be kept as `JARVIS_MODEL_HOST` in GitHub variables for later automation, but the current gateway reads `JARVIS_MODEL_URLS` from the VM environment file. Do not give the CI identity access to the model port or PostgreSQL.

## Workflow triggers

1. Every pull request and push to `main` runs two jobs: the .NET job restores locked NuGet packages, builds the gateway, Flow library, and MCP host, runs the behavior and release checks, and uploads a commit-named artifact; the edge job validates the HAProxy configuration and uploads its own artifact. The SDK is pinned by [`global.json`](../../global.json).
2. MI staging deployment waits for both jobs to pass. A push to `main` deploys the .NET release to MI only when `JARVIS_AUTO_STAGING=true`. Otherwise, choose **Build and deploy JARVIS → Run workflow** and select `staging`. On a push to main with JARVIS_AUTO_EDGE=true, the edge job follows a successful MI deployment. Manual MI runs skip HA. See the [edge guide](../edge/README.md) for host setup and independent rollback.
3. Production deployment is manual and also requires `JARVIS_PRODUCTION_READY=true`. Leave this variable unset until the production gaps below are closed.
4. A failed post-deploy check restores the prior compiled release immediately. The workflow then rebuilds the restored commit. **Roll back JARVIS** does the same on request.

The build packages only published gateway and MCP files with stable archive metadata. Repeat builds of one commit must have the same checksum; the VM rejects a different archive under an existing commit SHA.

The repository has no Lenovo model or database service source yet. A push cannot build or deploy those services until they exist in the repository and the Lenovo has a dedicated deployment path. Model weights and database contents must stay outside CI artifacts.

The rollback rebuild produces a new checked artifact. It does not replace the running, known-working artifact. The VM keeps release directories; do not remove the last two working releases. Database schema changes must remain compatible with the prior app release.

## GitHub configuration

Set these repository variables in **Settings → Secrets and variables → Actions → Variables**:

| Variable | Value |
|---|---|
| `JARVIS_UBUNTU_HOST` | Ubuntu VM Tailscale DNS name or IP; no address is hard-coded in the workflow |
| `JARVIS_SSH_USER` | Dedicated VM deployment account |
| `JARVIS_UPLOAD_DIR` | Absolute VM path writable by that account, such as `/home/deploy/jarvis-inbox` |
| `JARVIS_SSH_KNOWN_HOSTS` | Verified SSH host-key line for the VM; obtain and check it outside the workflow |
| `TS_OAUTH_CLIENT_ID`, `TS_AUDIENCE` | Tailscale GitHub OIDC identity values for `tag:ci` |
| `JARVIS_AUTO_EDGE` | Enable after HA provisioning and a successful private TLS check |
| `JARVIS_EDGE_HOST`, `JARVIS_EDGE_KNOWN_HOSTS` | HA tailnet IPv4 and verified SSH host key line |
| `JARVIS_AUTO_STAGING` | `true` only after staging is bootstrapped |
| `JARVIS_PRODUCTION_READY` | `true` only after production checks are met |
| `JARVIS_MODEL_HOST` | Optional placeholder for the Windows model host; not read by these workflows yet |

Set `JARVIS_SSH_KEY` as a GitHub Actions **secret**. Its public key belongs only on the dedicated VM deployment account. Restrict `tag:ci` with Tailscale grants to the MI and HA SSH ports. Configure the account's `sudo` access for the root-owned release script only. Never store the production client certificate or database password in GitHub Actions.

## One-time Ubuntu setup

Verify `dotnet --list-runtimes` includes ASP.NET Core 10 and .NET 10. Also verify Python 3, OpenSSL, `curl`, `tar`, `systemd`, Tailscale, and SSH. The MCP host currently starts through the `dotnet` executable.

For staging, run `sudo bash middleware/deploy/bootstrap-staging.sh "$PWD"` from the repository root. It verifies the .NET runtime, creates the `jarvis` service user and `virus-deploy` upload account, installs the unit and release script, creates staging certificates, and enables the service without starting it. It preserves existing VM configuration and certificate files. The service user can read its TLS key and write its state directory; the deployment account can invoke only the staging deploy and rollback commands through `sudo`.

Production needs its own state directory, configuration, certificates, and readiness checks before its gate is enabled.

The bootstrap script installs these repository files on the VM:

```text
middleware/deploy/jarvis-gateway@.service → /etc/systemd/system/jarvis-gateway@.service
middleware/deploy/jarvis-release.sh      → /usr/local/sbin/jarvis-release (mode 0750)
middleware/deploy/staging.env.example     → /etc/jarvis/staging.env
middleware/deploy/deploy-staging.env.example → /etc/jarvis/deploy-staging.env
```

Use the matching production examples only after the production gate is met. Set the real certificate paths, listening address, model address, and storage paths. Keep the VM files outside Git. Run `systemctl daemon-reload` after installing the unit.

### First staging release

The smoke check uses its **own staging project**. Create a client certificate with Client Authentication extended key usage on the VM. Keep its private key on the VM, and approve its public certificate for `deployment-smoke` through the gateway's local `device approve` command. This does not approve the CI runner for the normal user project.

Before the first automated deployment, download the CI artifact to the VM upload directory and stage it without starting the service:

```sh
sudo /usr/local/sbin/jarvis-release stage staging <commit-sha> /absolute/upload/path/<commit-sha>.tar.gz
sudo -u jarvis env JARVIS_TASK_DB_PATH=/var/lib/jarvis/staging/tasks.sqlite3 \
  dotnet /opt/jarvis/staging/releases/<commit-sha>/gateway/Jarvis.Middleware.dll \
  device approve deployment-smoke /etc/jarvis/tls/staging-smoke.pem
```

The archive's `.sha256` file must be beside it. Then enable the staging systemd unit and trigger the staging workflow. The release script checks the new service with the staged certificate. A production environment needs its **own** smoke certificate and database approval.

## Production gate

The current build is suitable for an isolated demo. Keep `JARVIS_PRODUCTION_READY` unset until the SQLite store is replaced with PostgreSQL, migrations and backups are tested, readiness checks cover the real model and MCP path, the Supertonic REST API is deployed, and long tasks can survive a gateway restart. The current `/health` endpoint alone is not a full readiness check; the release script also calls `/chat` with an approved certificate.

If the previous release directory is missing, the rollback script stops instead of claiming a successful recovery. Restore the saved artifact or rebuild that commit before retrying. A source-code `git revert` is separate from switching the running release; it creates a new commit and follows the normal build/deploy path.

# MI staging | NIM setup
Deploy the new gateway before enabling NIM. Older gateways can ignore largeTask and return a local answer. Confirm the provider in each test. Leave HA and Lenovo unchanged.

## Install the secret on MI
Run in Bash on MI. Paste only the key at the hidden prompt. Do not include Bearer. Use the same procedure to rotate the key, then restart the unit and verify before revoking the old key.

```bash
sudo install -d -m 0700 /etc/jarvis/credentials
sudo bash -c 'set -eu; umask 077; read -rsp "NIM key: " key; echo; [[ -n "$key" && "$key" != *[[:space:]]* ]]; t=$(mktemp /etc/jarvis/credentials/nim.XXXXXX); printf "%s" "$key" > "$t"; mv -f "$t" /etc/jarvis/credentials/nim'
```

## Set the endpoint
From the updated repository root on MI, copy the template once. If the checkout is stale, use sudoedit to paste the template manually.

```bash
sudo install -m 0600 middleware/deploy/nim.env.example /etc/jarvis/nim.env
sudoedit /etc/jarvis/nim.env
```

Use the complete HTTPS chat completions URL and exact model ID from your account. Set Providers__nim__Enabled=true. The example allows only deployment-smoke. Only send synthetic content from that project. Replace it after verification with the exact approved project ID. Add further projects with numbered entries starting at 0. A large agent task sends its objective and tool results to the provider. Voice stays local. Never add keys to these variables.

Install the following **dedicated** drop-in. Verify the origin independently against the provider before changing it. Use only scheme and host with no trailing slash. A mismatched origin or missing credential can prevent startup.

```bash
sudo install -d /etc/systemd/system/jarvis-gateway@staging.service.d
sudoedit /etc/systemd/system/jarvis-gateway@staging.service.d/nim.conf
```

```ini
[Service]
EnvironmentFile=/etc/jarvis/nim.env
Environment=CredentialOrigins__nim=https://integrate.api.nvidia.com
LoadCredential=nim:/etc/jarvis/credentials/nim
```

## Test
```bash
sudo systemctl daemon-reload
sudo systemctl restart jarvis-gateway@staging
sudo systemctl is-active jarvis-gateway@staging
gateway() {
  sudo curl -fsS --retry 6 --retry-connrefused --retry-delay 1 --max-time 150 \
    --cacert /etc/jarvis/tls/staging-server.pem --cert /etc/jarvis/tls/staging-smoke.pem \
    --key /etc/jarvis/tls/staging-smoke.key --json "$2" \
    "https://127.0.0.1:5187/api/v1/projects/deployment-smoke/$1"
}
gateway chat '{"message":"Reply OK"}'
gateway chat '{"message":"Reply OK","largeTask":true}'
```

Expect ollama then nim. For an agent test, use the following single request without automatic retries.

```bash
sudo curl -fsS --max-time 150 --cacert /etc/jarvis/tls/staging-server.pem \
  --cert /etc/jarvis/tls/staging-smoke.pem --key /etc/jarvis/tls/staging-smoke.key \
  --json '{"objective":"Request approval for demo.submit with summary Staging check. Return only the approval JSON proposal. Do not execute."}' \
  https://127.0.0.1:5187/api/v1/projects/deployment-smoke/agent/tasks
```

Expect awaiting_approval. Add largeTask true to the JSON to test cloud proposals separately. Do not approve test tasks. If the model rejects response_format, set JsonMode=false and retest. The parser still requires a valid action.

## Operation
Restart after settings changes. Limits apply per gateway process and provider. Each model call uses one request. Busy chat returns 429, disabled or unauthorized large tasks return 403. Inspect task status for agent failures. No automatic fallback or retry. Local settings in staging.env include JARVIS_MODEL_CONCURRENCY per worker, JARVIS_MODEL_RPM (0 disables), JARVIS_MODEL_TIMEOUT_SECONDS and JARVIS_AGENT_THINK. To add another compatible provider, repeat the provider block with another name, its own credential and origin, then select it with Routes__LargeTask. Protocol changes require code.

## Emergency rollback
Remove only the dedicated drop-in from service configuration. This also works if the key is missing.
```bash
sudo mv /etc/systemd/system/jarvis-gateway@staging.service.d/nim.conf /etc/systemd/system/jarvis-gateway@staging.service.d/nim.conf.disabled
sudo systemctl daemon-reload
sudo systemctl restart jarvis-gateway@staging
```
Repeat the local chat check. Confirm largeTask is denied.

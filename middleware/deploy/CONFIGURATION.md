# Deployment configuration map

Use a single release artifact for the .NET gateway and MCP host. Keep configuration outside the artifact so the same build can run in staging and production. The workflow and VM setup are described in [README.md](README.md).

## Where each setting belongs

| Place | Values | Rule |
|---|---|---|
| CI variables | .NET SDK version, target runtime, artifact retention, deployment environment, VM host alias, release root, service name | Nonsecret build and deployment choices. |
| CI secrets or short-lived identity | Tailscale deployment identity and SSH credential, if CI deploys directly | Scope access to this repository and the VM deployment service. Do not put the production client certificate in CI. |
| VM environment file | HTTPS bind address, server certificate paths, model/STT/TTS addresses, model name, concurrency limits, MCP path, database location | Keep the file outside `/opt/jarvis/releases/`; protect it from other VM users. |
| Project data store | One approved device certificate per project, task state, events, approvals, and audit | Device approval remains a VM-local administrative action. Do not turn it into a CI variable. |

ASP.NET Core reads environment variables through its normal configuration provider. The local example is [`../.env.example`](../.env.example). This example file is not loaded automatically; the shell or `systemd` must supply its values. GitHub Actions variables and secrets are separate from the VM environment file.

## Settings the current code reads

| Setting | Purpose | Current behavior |
|---|---|---|
| `ASPNETCORE_URLS` | HTTPS listening address | Set this to a private VM interface. |
| `ASPNETCORE_Kestrel__Certificates__Default__Path` / `ASPNETCORE_Kestrel__Certificates__Default__KeyPath` | Server TLS certificate and key | Required for HTTPS deployment. |
| `JARVIS_MCP_DLL` | MCP server DLL path | The gateway launches it with `dotnet`. |
| `JARVIS_TASK_DB_PATH` | Local task/device database path | **SQLite only** today; this is not a PostgreSQL connection string. |
| `JARVIS_DEMO_MODE` | Fixed local demo responses | Use `1` for demo; omit or set `0` for real model calls. |
| `JARVIS_MODEL_URLS` | Comma-separated Ollama worker origins | Multiple URLs enable worker selection and failover. |
| `JARVIS_TEXT_MODEL` | Ollama model identifier | Defaults to `gemma4:e2b`; verify the installed identifier on the model host. |
| `JARVIS_MODEL_CONCURRENCY` | In-flight calls per model worker | Default 1; allowed range 1–32. |
| `JARVIS_PROJECT_CONCURRENCY` | In-flight API requests per project | Default 4; allowed range 1–128. This is one shared limit value for all projects. |
| `JARVIS_PROJECT_QUEUE` | Waiting API requests per project | Default 8; allowed range 0–1024. |
| `JARVIS_STT_PROVIDER` | Speech adapter | Set to `ollama` for Gemma transcription; otherwise the existing raw WAV adapter is used. |
| `JARVIS_STT_URL` / `JARVIS_STT_MODEL` | Transcription endpoint and model | For Gemma, use the private Ollama `/v1/audio/transcriptions` URL and `gemma4:e2b-it-q4_K_M`. |
| `JARVIS_TTS_URL` | Separate speech synthesis endpoint | Optional; voice chat still returns saved text if TTS is unavailable. |
| `JARVIS_SEARCH_URL` | SearXNG JSON search endpoint reachable from MI | Optional. Without it, Gemma can propose `web.fetch` but not `web.search`; see `WEB.md`. |
| `JARVIS_MODEL_CONTEXT` / `JARVIS_MODEL_TEMPERATURE` | Ollama chat options | Default 2048 tokens and 0.1. Test a larger context before changing it. |
| `JARVIS_CONVERSATION_DB` | PostgreSQL connection string for chat memory | Required for chat in the new release; keep it in the protected VM environment file. Use `Search Path=conversation`. |
| `JARVIS_OCR_URL` / `JARVIS_MIRAGE_URL` | Private Lenovo vision endpoints | Configure `/parse` and `/describe` on MI; see `VISION.md`. |
| `JARVIS_CONTEXT_RECENT_MESSAGES` / `JARVIS_CONTEXT_RETRIEVED_MESSAGES` | Chat context selection | Defaults: 20 recent messages and 3 matching older excerpts. |
| `JARVIS_CONTEXT_LOCAL_TOKENS` / `JARVIS_CONTEXT_LOCAL_RESERVE` | Local Gemma prompt budget | Defaults: 2048 tokens and 512 reserved. The count is estimated. |
| `JARVIS_CONTEXT_CLOUD_TOKENS` / `JARVIS_CONTEXT_CLOUD_RESERVE` | NIM prompt budget | Defaults: 262144 tokens and 4096 reserved. Confirm the hosted route limit. |

## Settings to add before production deployment

1. Configure `JARVIS_CONVERSATION_DB` for chat memory while retaining `JARVIS_TASK_DB_PATH` for tasks and device approvals. Use a dedicated DB role. Keep its credential on the VM.
2. `JARVIS_MCP_COMMAND`: the executable used to start MCP, if the VM should run a self-contained MCP publish instead of `dotnet`.
3. Validated model and speech timeouts, model failure cooldown, and task step limit. Fail startup on invalid values rather than silently using a default.
4. A real readiness check for PostgreSQL, the MCP host, and at least one model worker. The current `/health` route can say `ok` with zero workers.
5. A durable background task worker before automated restarts can safely resume interrupted tasks.

Keep these fixed in code: HTTPS client-certificate enforcement, project-scoped device approval, tool allowlists, approval before a write, and limits on configurable numeric values. A deployment variable must not disable these checks.

## Release map

```text
CI: build + checks → publish gateway and MCP → versioned artifact
VM staging: separate database + config → smoke test with staging device
VM production: backup → compatible migration → switch release → restart → readiness check
Failure: return to previous release; restore a database backup only with an explicit recovery plan
```

## Rollback and automatic rebuild

Record the deployed commit SHA and artifact checksum for every release. Keep the last known working release on the VM.

1. If a production smoke check fails, switch `current` back to the last known working artifact and restart the service. Do this before a new build so recovery does not wait for package restore or CI.
2. Automatically start a CI job for that previous commit SHA. The job restores locked dependencies, runs checks, and publishes a fresh artifact. Keep the running artifact in place until this rebuild passes.
3. Retain the last two working release directories on the VM. If the old artifact is missing, rollback stops; rebuild or restore that release before retrying.
4. A source-code revert is different: it creates a new commit that undoes a change. The normal CI job builds that new commit before deployment.

Use backward-compatible database migrations across at least the current and previous app releases. A code rollback alone does not undo a PostgreSQL schema change. Keep database backups and test restores separately.

The gateway has been deployed through GitHub Actions. New context selection and search changes in this branch still require a new release and live verification.

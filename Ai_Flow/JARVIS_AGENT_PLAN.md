# JARVIS | Agent routing and recovery
Design review • proposed configuration only • no runtime support yet

## Request path
Approved device → HAProxy (TLS passthrough) → MI (.NET 10, project authorization, routing, tool policy)
- MI → Lenovo Ollama for local chat, voice transcripts and private tasks.
- MI → NVIDIA hosted API for explicitly approved large tasks only.
- MI → scoped MCP tools for evidence and patch proposals.
- MI → durable task store. Keep SQLite during the first single-gateway pilot. Move to Lenovo PostgreSQL after a tested migration and restore. Keep one authoritative writer.

Keep provider credentials and external AI traffic on MI. A client sends a task type and project identity. MI verifies device access and derives the route from server policy. Reject arbitrary URLs, headers, model overrides and key names from clients, tools and model output.

## Proposed MI settings
Store outside release folders. Example only. Replace the sample model with one available to your account.

```json
{
  "providers": {
    "local": {
      "protocol": "ollama",
      "endpoint": "http://100.116.133.36:11434/api/chat",
      "model": "gemma4:e2b-it-q4_K_M",
      "maxConcurrent": 1,
      "timeoutSeconds": 120
    },
    "nim": {
      "enabled": false,
      "protocol": "openai-chat",
      "endpoint": "https://integrate.api.nvidia.com/v1/chat/completions",
      "credential": "nim-key",
      "model": "nvidia/nemotron-3-super-120b-a12b",
      "maxConcurrent": 1,
      "requestsPerMinute": 5,
      "maxOutputTokens": 2048,
      "timeoutSeconds": 120
    }
  },
  "routes": {"chat":"local","voice":"local","agent":"local","largeTask":"nim"},
  "cloudProjects": [],
  "automaticCloudFallback": false
}
```

Limits are operator choices. Verify account quotas separately. Disabled or unauthorized routes return an explicit error. Keep existing Ollama settings as the default when no registry exists. Reject invalid configuration at startup.

1. Load the registry from a root-managed MI file. Use systemd LoadCredential for each secret. Read the named file from CREDENTIALS_DIRECTORY. Keep secret values out of Git, workflow artifacts, task records and logs.
2. Bind each credential to an approved HTTPS origin in separate administrator policy. Disable redirects. Attach authorization only to the selected request. Permit private HTTP only for the designated local service.
3. To rotate a key, install the replacement on MI, restart the staging unit, test an approved synthetic request, then revoke the old key. Restore the previous credential if the test fails. A new origin requires policy review. New protocols or authentication methods require an adapter.
4. Use a shared per-provider limiter across chat and task requests. Create HTTP clients through IHttpClientFactory. Bound the queue and honor cancellation. Respect Retry-After on 429. Stop on 401/403. Never repeat a tool write after an uncertain result.
5. Keep ModelPool as the Ollama adapter. Add an OpenAI-compatible chat adapter. Return the actual provider and model to ChatController. Pass the verified project and task class into the router from TaskEngine. Keep strict Proposal validation and MI approval checks for every provider.

## Recovery and tool policy
Start with planner, diagnostics, schema and patch roles in one process. Grant each role only its tools. Treat logs, SQL results and repository text as untrusted data. Redact sensitive content before storage and before any approved export. Use parameterized queries against approved views with row and time limits. Generate diffs against a pinned commit. Require separate human approval before applying a diff or triggering deployment.

Extend the supplied handoff with project_id, repo_sha, checkpoint_version, role, step_status, evidence_refs, pending_approval_id and operation_id. MI creates IDs and verifies ownership. Bind approvals to project, exact action, arguments and revision. Store findings with evidence and timestamps. A next_action is a suggestion.

Commit checkpoint and handoff together. Claim work only if the version still matches. Record write intent before execution. On restart, reconcile uncertain writes with the target system before continuing. If the store is unavailable, pause actions that need state or authorization. Never start a second independent task history.

## Release gates
- First reproduce the failed Gemma approval task. Test deny, approve, replay and wrong-project access with harmless tools.
- Test simultaneous chat and agent calls against one shared slot. Test malformed JSON, missing key, redirects, 429, timeout and local outage. Verify zero external requests without permission.
- Confirm a settings-only model change and key rotation in staging. Confirm a release rollback retains compatible settings. Keep cloud disabled until these checks pass.
- Test two workers claiming the same checkpoint and a crash after a tool write. Expect one effect. Verify restore before moving the database.
- Add pgvector only after measuring search misses. Filter by project and revision, track embedding version and re-index on model changes. Add Redis only if measured coordination delays justify a second service.

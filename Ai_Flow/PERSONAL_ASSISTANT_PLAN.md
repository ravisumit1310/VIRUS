# JARVIS personal assistant plan

Status — design proposal. Current runtime supports text chat, limited demo tools and approval. Email, durable conversation memory and local coding execution are new work.

## Architecture

- Ben Flutter app and JARVIS CLI provide chat, microphone input, activity, approvals and settings.
- HAProxy routes authenticated connections to MI.
- MI owns conversation assembly, provider routing, connector credentials, task state, authorization and the action ledger.
- Lenovo hosts local models and the planned PostgreSQL store. The current middleware still uses SQLite.
- A separate worker on each approved client performs repository reads, edits and tests on that client. It establishes an outbound authenticated connection to MI.
- All external AI and application connector calls originate on MI. Builds and shell commands execute on the selected client. Model inference executes on Lenovo or the selected cloud provider.
- Private network transport and per-device authorization remain separate controls. Add account and multi-device membership before connecting CLI and phone to the same project. Current one-device-per-project storage must migrate without replacing the CLI certificate.

## Priority 1 — Conversation memory

Current ModelPool and ProviderRouter send one user message each time. Introduce server-issued conversation IDs and ordered message history. Store user turns, assistant messages, tool outcomes and explicit decisions. Never persist hidden model reasoning.

Use tables for conversations, messages, task checkpoints, approved memories, tool runs, approvals and device memberships. Start with database migrations and a verified PostgreSQL backup/restore. A repository abstraction can preserve SQLite for development.

Construct context from system policy, approved preferences, a rolling summary, recent turns and relevant evidence. Enforce a token budget per model. Store summary provenance and source message ranges. Keep exact important facts outside summaries. Allow view, correct, delete and forget. Deletion must also remove derived retrieval records. Backups have documented retention.

Conversation IDs must be checked against the authenticated account and project on every request. Concurrent turns need ordering or explicit branching. Changing providers must re-check cloud permission for the entire selected history. Existing local-only messages cannot silently become cloud context.

Acceptance — remember a supplied fact after client and MI restarts, continue the same conversation on another enrolled device, forget a fact, and reject cross-project conversation access.

## Priority 2 — Frontend and permission experience

Provide five surfaces:
1. Conversation with a model indicator, stop button, text and push-to-talk.
2. Activity with queued, running, awaiting approval, failed and completed tasks.
3. Approval preview for exact recipients, content, attachments, code diff or command.
4. Memory with editable preferences and a delete action.
5. Connections with granted scopes, device list, revoke controls and cloud permissions.

Use a small set of typed cards rendered by Flutter. Model output can propose a card type and content. It cannot define executable UI code or approve its own actions. Provide streaming events and reconnect using the last event ID.

## Priority 3 — Voice

Use push-to-talk first with visible recording status and cancellation. Benchmark whisper.cpp on the Mac, and an appropriate small model on Lenovo for phone recordings. Keep recognition on the same private system unless cloud transcription is explicitly selected. Connect existing Supertonic synthesis through an authenticated internal service.

Show the transcript before sensitive actions. Do not treat a transcribed yes as approval to an unrelated or expired request. Keep raw audio retention off by default. Wake words and background operation are separate future work.

Acceptance — record, transcribe, answer, speak, interrupt and recover from a dropped connection.

## Priority 4 — Gmail

No Workspace purchase is required just to begin a personal Gmail integration. Create a Google Cloud project and OAuth client. Prefer Personal mode if available and this project will remain exclusive to its creator. It cannot later convert to an External or Internal project. External Testing authorizations have expiry constraints.

Keep the connector behind MI. Select the Google-supported REST or MCP access path appropriate to the application's current classification and quota policy. Verify policies again before distribution.

Start with gmail.readonly, explicit searches and selected threads. Generate reply text inside JARVIS. Add Gmail draft persistence only when needed. gmail.compose includes permission to send, so application policy must separately prevent sending without approval. Alternatively, keep drafts in JARVIS and add gmail.send when approved sending is introduced.

Encrypt refresh tokens, keep encryption keys outside the database, support revocation, and keep tokens out of model prompts. Restrict attachment processing and remote images. Use incremental synchronization instead of loading the mailbox into every prompt.

Approval binds account, thread, recipients including CC/BCC, body and attachments. Any change invalidates the approval. Record the send attempt and reconcile uncertain outcomes before retrying. Never automatically resend after a timeout.

Acceptance — read a selected thread, generate a grounded draft, edit, approve one send to a test recipient, reject approval replay and stop after OAuth revocation.

## Priority 5 — Client coding worker

Start with one workspace on the Mac and one running task. Use a disposable Git worktree and a separate low-privilege process or isolated environment. A worktree alone is not a security sandbox.

Issue narrow task permissions tied to a device, repository, revision and expiry. Bound file access, command time, output and network access. Do not inherit personal OAuth secrets or deployment credentials. Revalidate a diff against the original revision before applying it.

Pilot Aider as an independently versioned coding component. It supports an OpenAI-compatible endpoint, but current JARVIS chat is not compatible. Implement a restricted MI compatibility endpoint for messages, model selection and supported options. If the chosen client cannot present mTLS certificates directly, use a localhost bridge with a short-lived per-process credential and MI mTLS. Never expose an unauthenticated forwarding port. Validate options rather than forwarding arbitrary request fields.

Benchmark NIM on representative edit/test tasks. Retain the option to choose another provider. Do not assume a framework guarantees Claude Code-equivalent results.

Remote phone requests target an online client. When it is offline, show queued status. Expire unsafe stale actions. File changes, test output and final diffs return to MI. Merging, pushing and deployment retain separate user authorization.

Acceptance — fix a fixture bug, run its tests locally, show the diff, undo it, block paths outside the workspace and stop a timed-out command. Test an adversarial repository file asking for credentials.

## Open-source selection

- modelcontextprotocol/csharp-sdk — retain the existing .NET MCP integration.
- pgvector/pgvector — add retrieval after conversation storage works.
- ggml-org/whisper.cpp — pilot private speech recognition.
- Aider-AI/aider — first coding engine candidate.
- aaif-goose/goose — alternative general agent to compare if Aider does not fit.
- toon-format/toon — optional encoding for repetitive structured tool results. Benchmark against compact JSON with the actual model.
- vercel-labs/json-render — useful reference for UI generated from constrained JSON. Flutter needs its own renderer or a verified compatible adapter.
- Ponytail — existing local instruction skill. It guides coding behavior and scope. It provides no execution, memory or access-control system.

Choose one coding engine. Check license, activity, dependencies and security at a pinned version before adopting a project. Use APIs or subprocesses instead of merging entire repositories.

## LinkedIn

Plan content drafting from text you provide first. API access is permission-specific and many capabilities require approval. A Premium subscription does not establish developer permission. Confirm required API products before planning feed or inbox automation.

## Security and recovery

Treat email, documents, webpages and repository files as untrusted evidence. Separate mail tools from shell tools by role and task. Enforce permissions in MI and the client worker. Prompt wording alone is insufficient.

Use project data classification to decide what may leave the private network. Show selected data before first cloud export. Use task step, token and wall-time budgets. Revoke devices and connectors independently.

Keep a durable action ledger and explicit uncertain status after interrupted writes. PostgreSQL on Lenovo adds a dependency on that host, so test backups and define degraded behavior. Redis is optional and is not the authoritative task store.

## Sources

- https://support.google.com/cloud/answer/15549945
- https://support.google.com/cloud/answer/13464323
- https://developers.google.com/identity/protocols/oauth2
- https://developers.google.com/workspace/gmail/api/auth/scopes
- https://developers.google.com/workspace/gmail/api/guides/quotas
- https://learn.microsoft.com/en-us/linkedin/shared/authentication/getting-access
- https://aider.chat/docs/llms/openai-compat.html
- https://github.com/Aider-AI/aider
- https://github.com/aaif-goose/goose
- https://github.com/modelcontextprotocol/csharp-sdk
- https://github.com/pgvector/pgvector
- https://github.com/ggml-org/whisper.cpp
- https://github.com/toon-format/toon
- https://github.com/vercel-labs/json-render
- https://genai.owasp.org/llmrisk/llm01-prompt-injection/

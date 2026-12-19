# Ben to MI API map

All calls go to the .NET 10 MI gateway over HTTPS with the approved Android client certificate. The app does not hold model provider keys and does not call Gemma, MCP, or PostgreSQL directly.

## Existing MI endpoints

| Purpose | Route | Current limitation |
|---|---|---|
| Text chat | `POST /api/v1/projects/{project}/chat` | One reply. Ben also understands `conversationId` when MI's newer conversation store is deployed. |
| Voice | `POST /api/v1/projects/{project}/voice` | Always starts an agent task after transcription. |
| Start task | `POST /api/v1/projects/{project}/agent/tasks` | Runs inside the request. |
| Task and events | `GET /api/v1/projects/{project}/agent/tasks/{id}` and `/events` | Useful for history; no live stream. |
| Server tool approval | `POST /api/v1/projects/{project}/approvals/{id}` | Covers server side demo writes, not Android phone actions. |

## Contracts to agree before connecting the UI

1. Durable conversation and turn IDs shared by text and voice.
2. Asynchronous task creation, cancellation, and resumable progress events.
3. Separate transcription and speech output calls, so a voice message can be chat or a task.
4. Phone action proposal with ID, type, validated arguments, expiry, and user confirmation. The Android app executes only an allowlisted action and reports its result to MI.

Keep project scoped certificate authorization on MI. The current deployed version may allow only one approved certificate per project; use the dedicated `ben` project for the phone.

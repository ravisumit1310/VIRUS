# Conversation memory

The deployed gateway already stores chat messages in PostgreSQL on Lenovo. The CLI has resumed a conversation and recalled a saved fact. This branch adds bounded prompt construction and older-message search. **These new changes are local code until deployed to MI.**

## Request flow

1. The CLI or Ben sends a message, project, and optional conversation ID to MI over mTLS.
2. MI checks device and project access. `ConversationStore` loads up to 20 recent messages from PostgreSQL.
3. When the recent set is full, MI searches older messages in that conversation with PostgreSQL full-text search. It returns up to three short excerpts that match the current question.
4. `ConversationContextBuilder` estimates prompt size, reserves output space, and keeps as many recent contiguous turns and older excerpts as fit. If the latest answer alone is too large, it keeps a marked excerpt from its start and end so a follow-up can still refer to it. It chooses a smaller budget for local Gemma than for NIM.
5. The selected model receives that bounded prompt. MI saves the new user and assistant messages as a pair and returns the conversation ID.

The stored transcript is **not shortened**. `GET /api/v1/projects/{project}/chat/{id}` returns all saved messages for that project. A matching older excerpt is prompt context, not a generated summary. Search is lexical, so a synonym may miss a fact. Explicit self-introductions (`My name is ...` or `I am Name`) now save the user's name as a project-scoped fact. The gateway sends that short fact with later prompts, including new conversations in the same project. Existing transcripts are checked for an introduction when the fact table is empty. Other facts do not yet get extracted, and older search remains conversation-scoped.

The chat route has no live web-search or page-fetch tool. Local Gemma and NIM receive prompt messages only. Internet access requires a separate, controlled tool integration and is not implied by using a hosted model.

## Default budgets

| Setting | Default | Purpose |
|---|---:|---|
| `JARVIS_CONTEXT_RECENT_MESSAGES` | 20 | Maximum recent messages read for chat. |
| `JARVIS_CONTEXT_RETRIEVED_MESSAGES` | 3 | Maximum matching older excerpts. |
| `JARVIS_CONTEXT_LOCAL_TOKENS` | 2048 | Local input and output window budget. |
| `JARVIS_CONTEXT_LOCAL_RESERVE` | 512 | Space reserved for output and tokenizer variance. |
| `JARVIS_CONTEXT_CLOUD_TOKENS` | 262144 | Hosted NIM window budget. Confirm against the actual endpoint. |
| `JARVIS_CONTEXT_CLOUD_RESERVE` | 4096 | Space reserved for output and tokenizer variance. |

Token size uses a UTF-8 byte estimate, **not** the model tokenizer. The middle of a long answer can be omitted from the next prompt; a follow-up that needs those exact details may require a larger model context. Verify actual token usage on both providers and tune the settings before relying on very long chats. A single new message that exceeds the budget returns HTTP 413. Storage or model failure returns 503 and does not append a message pair.

## Code map

- `Controllers/ChatController.cs`: HTTP contract, project route, chat and image entry points.
- `Data/ConversationStore.cs`: PostgreSQL schema, transcript reads, older search, and atomic append.
- `Services/ConversationContextBuilder.cs`: context selection and route budgets.
- `Services/ProviderRouter.cs`: local Gemma or NIM selection.
- `Services/VisionService.cs`: OCRia and Mirage preprocessing for image chat.
- `Checks/ContextChecks.cs`: bounded-context behavior checks.

Task state, approvals, and device records remain in MI SQLite. Neither client connects directly to PostgreSQL. The app stores only the active conversation ID locally; the transcript remains on Lenovo.

## Deploy and verify

Keep `JARVIS_CONVERSATION_DB` in protected `/etc/jarvis/staging.env`. The database role needs permission to create the new GIN search index on first startup. Retain the existing mTLS and tailnet access controls. After deployment:

1. Start a long conversation, save a unique fact, and add more than 20 messages.
2. Ask for that fact using the same ID. Confirm a matching older excerpt is recalled.
3. Resume the ID from the CLI and Ben. Confirm both see the same stored transcript.
4. Repeat with local Gemma and an approved NIM route. Check prompt size and gateway logs.
5. Test a too-large message (413) and a model outage (503); confirm failed turns were not saved.

Back up the database and prove restore separately. Do not place database passwords, certificates, or private profile data in the repository.

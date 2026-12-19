# Conversation memory deployment

Current status — code prepared, but the new release is not active on MI. MI can reach Lenovo PostgreSQL at 100.116.133.36:5432 and negotiate TLS. The server certificate includes that IP address. Password login, CA verification, and schema creation from MI are not yet verified. The MI staging gateway still needs `JARVIS_CONVERSATION_DB`; without it, the chat smoke check returns HTTP 503 and deployment rolls back.

## Lenovo Windows

Install or verify PostgreSQL. Create a dedicated login and database for JARVIS conversations. Give that login ownership of its own database and no rights to other databases. Configure PostgreSQL to accept a connection over a private Tailscale path. Use TLS on PostgreSQL, a firewall rule limited to MI, and a Tailscale grant for MI to Lenovo port 5432. No Internet port forwarding. Back up the database and prove restore.

The database login needs CREATE TABLE and CREATE INDEX within its database for the initial schema. Startup creates jarvis_conversations and jarvis_messages. After the first startup, restrict schema privileges if desired.

On MI, verify the route before activation.

```sh
pg_isready -h 100.116.133.36 -p 5432
```

If the Windows host keeps PostgreSQL bound to loopback, an approved Tailscale Serve TCP route can forward its private tailnet port to 127.0.0.1:5432. Confirm TLS through the route. Test authentication with psql and require SSL. Do not place the database password in a repository, screenshot or chat.

## MI

Configure JARVIS_CONVERSATION_DB for the gateway service in `/etc/jarvis/staging.env`, outside the release. Keep the whole value quoted because it contains spaces. It is a PostgreSQL connection string such as:

```text
JARVIS_CONVERSATION_DB="Host=100.116.133.36;Port=5432;Database=jarvis;Username=jarvis_app;Password=REPLACE_LOCALLY;Search Path=conversation;SSL Mode=VerifyFull;Root Certificate=/etc/jarvis/tls/lenovo-postgres-ca.pem"
```

For VerifyFull, use a host name that appears on the PostgreSQL certificate. An IP address works only if it appears in the certificate subject alternative names. Copy only the Lenovo CA public certificate to MI; never copy its private key. The current application uses JARVIS_CONVERSATION_DB directly. Protect the environment file and systemd access accordingly. Apply configuration, restart staging, and verify health, local chat and NIM chat through the approved test certificate. The existing task and approval database remains SQLite during this phase.

## API contract

POST /api/v1/projects/{project}/chat accepts message, largeTask and optional conversationId. The response includes conversationId. GET /api/v1/projects/{project}/chat/{id} returns the ordered messages. Both calls require the project's approved device certificate. A missing or other-project ID returns 404. Concurrent turns for the same ID receive 409. The newest 20 turns are sent to the selected model. There is no summary or search yet.

The CLI holds an ID for the current process. Use /resume <id> in a later session. The phone must use the same project, preserve the ID in local app state and authenticate with its own approved certificate. Approval now permits several device fingerprints per project. Use device revoke <project> <fingerprint> to revoke one, or omit the fingerprint to revoke all.

## Verification

1. Send a message that contains a harmless unique fact. Record the returned conversationId.
2. Send a second message with that ID. Ask for the fact and confirm that the answer refers to it.
3. Switch largeTask between false and true using that ID. Confirm the project permits cloud export.
4. Restart MI and continue with the same ID.
5. Fetch the ID from another approved device in the same project.
6. Verify an unauthorized project cannot read or continue it.
7. Restore a database backup and repeat the read.

Do not send sensitive local history to NIM without selecting largeTask deliberately. The first release has a 20-turn context window. A later version can add summaries and user-controlled deletion.

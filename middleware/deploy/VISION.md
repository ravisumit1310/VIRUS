# Private vision flow

Status: MI can reach the Lenovo OCRia and Mirage `/health` routes. The gateway integration is in source but is not active on MI until a deployment passes its conversation database smoke check.

```text
Approved client --mTLS--> MI /chat/vision
                              |-- OCRia /parse (PNG, JPEG, PDF)
                              `-- Mirage /describe (PNG, JPEG only)
                          -> combined visual context -> Gemma or selected NIM route
                          -> PostgreSQL conversation -> response
```

Configure these in the protected gateway environment file, not in the client:

```text
JARVIS_OCR_URL=http://100.116.133.36:11500/parse
JARVIS_MIRAGE_URL=http://100.116.133.36:11501/describe
```

The Tailscale policy must permit MI `100.110.80.26` to Lenovo `100.116.133.36` on TCP 11500 and 11501. Do not grant client devices direct access to these ports. Existing Ollama 11434 and PostgreSQL 5432 rules remain separate.

An approved client calls `POST /api/v1/projects/{project}/chat/vision` with `multipart/form-data`:

- `file`: PNG, JPEG, or PDF, up to 10 MB
- `message`: optional question, up to 4,000 characters
- `conversationId`: optional existing conversation UUID
- `largeTask`: optional boolean; only use `true` when the project permits NIM and the file's extracted content may be sent to NIM

The response has the usual `answer`, `provider`, `model`, and `conversationId` fields. The extracted context is saved in the conversation so a later turn can refer to it. For images, OCRia and Mirage run independently; one may fail while the other succeeds. PDFs use OCRia only. If all applicable services fail, MI returns 503.

Example from MI with the staging smoke certificate:

```sh
curl --fail-with-body --cacert /etc/jarvis/tls/staging-server.pem \
  --cert /etc/jarvis/tls/staging-smoke.pem --key /etc/jarvis/tls/staging-smoke.key \
  -F 'file=@/path/to/test.png;type=image/png' -F 'message=What is in this picture?' \
  https://127.0.0.1:5187/api/v1/projects/deployment-smoke/chat/vision
```

Use a synthetic image for the first smoke check. The gateway sends image bytes only to the private Lenovo services. When `largeTask=true`, NIM receives the current extracted text and recent conversation history, which can include text extracted from earlier files.

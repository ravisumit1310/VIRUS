# Lenovo Gemma voice integration

This change keeps OCRia on port 11500, Mirage on port 11501, PostgreSQL on port 5432, and TTS separate. BEN sends WAV to MI. MI sends a multipart transcription request to Ollama, then sends the transcript through the same conversation service used by typed chat. The saved conversation ID lets the next turn retrieve prior context. Agent task mode uses the existing task route; its native tool proposals are validated against the allowlist, and `demo.submit` still requires approval.

## Test from MI before activation

Use the installed Tailscale connection on MI. Do not put database credentials or private keys in commands, logs, or this repository.

1. Check that `curl --max-time 10 http://100.116.133.36:11434/api/tags` succeeds and lists `gemma4:e2b-it-q4_K_M`.
2. Send `POST http://100.116.133.36:11434/api/chat` with `model=gemma4:e2b-it-q4_K_M`, `stream=false`, `think=false`, `keep_alive=-1`, `options={"temperature":0.1,"num_ctx":2048}`, and one user message. Check `message.content` is nonempty.
3. Send a 16 kHz mono PCM WAV to `POST http://100.116.133.36:11434/v1/audio/transcriptions` as multipart fields `model=gemma4:e2b-it-q4_K_M`, `response_format=json`, and `file=@sample.wav`. Check the JSON `text` is nonempty. Repeat with English, Hindi, and Hinglish samples and compare to known transcripts.
4. Measure first and subsequent chat/transcription response times. Test 4096 context in a separate request before raising the deployed 2048 setting.
5. From MI, verify PostgreSQL with the protected connection string, TLS `VerifyFull`, and a simple `SELECT 1`. Run a two-turn chat, restart MI, and verify the conversation ID retrieves both turns. Confirm an unapproved write proposal does not execute.
6. Check an unapproved tailnet device cannot reach Lenovo ports 11434 and 5432. Do not change Tailscale grants or expose Ollama publicly.

## Activate after those checks pass

Set these values only in MI's protected `/etc/jarvis/staging.env` when the live checks pass:

```text
JARVIS_MODEL_URLS=http://100.116.133.36:11434
JARVIS_TEXT_MODEL=gemma4:e2b-it-q4_K_M
JARVIS_MODEL_CONCURRENCY=1
JARVIS_MODEL_CONTEXT=2048
JARVIS_STT_PROVIDER=ollama
JARVIS_STT_URL=http://100.116.133.36:11434/v1/audio/transcriptions
JARVIS_STT_MODEL=gemma4:e2b-it-q4_K_M
```

Keep the existing `JARVIS_OCR_URL`, `JARVIS_MIRAGE_URL`, `JARVIS_CONVERSATION_DB`, and `JARVIS_TTS_URL`. `JARVIS_TTS_URL` may be empty while a TTS provider is being prepared; voice chat then returns text only.

The BEN debug APK is a local build artifact. Install it after MI activation to test microphone chat. The phone calls MI through HTTPS and does not call Lenovo directly.

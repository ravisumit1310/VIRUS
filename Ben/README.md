# Ben Android client

Ben is a Flutter client for the MI .NET gateway. Text chat, agent tasks, approval decisions, and voice tasks use MI's existing project API. Phone shortcuts open Android's dialer or message composer only after you confirm them. Model APIs and provider keys stay on MI.

## Authentication

1. Install a client certificate with **Client Authentication** usage in Android's credential store. Ben asks Android to select it; the private key is never copied into Flutter or bundled in the APK.
2. On MI, approve that certificate's **public PEM** for the same project that you enter in Ben. The MI gateway verifies the certificate during TLS and checks its fingerprint against the project registry for every request.
3. Enter a reachable **HTTPS** origin in Ben Settings. A public CA certificate uses Android's normal trust and hostname checks. For a private self-signed MI certificate, enter the exact server certificate SHA-256 fingerprint in the optional pin field. Ben rejects HTTP, redirects, and a changed pinned certificate.

The app does not create an account or receive an API key. Approval and revocation happen only through MI's local `device` command. Android KeyChain protects the imported private key, but a copied `.p12` file can still be imported elsewhere; remove transfer copies after installation.

## Prepare a phone certificate

If you do not already have a dedicated phone certificate, create one on a trusted machine **outside the repository**. Protect the private key and export a password protected `.p12` for Android:

```sh
umask 077
openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj '/CN=ben-phone' -addext 'extendedKeyUsage=clientAuth' -keyout ben-phone.key -out ben-phone.pem
openssl pkcs12 -export -inkey ben-phone.key -in ben-phone.pem -out ben-phone.p12 -name ben-phone
```

Install `ben-phone.p12` through Android Settings → Security → Install a certificate → VPN and app user certificate (wording varies by phone). Transfer only `ben-phone.pem` to MI. Use the gateway's real task database path, for example on the current staging layout:

```sh
sudo -u jarvis env JARVIS_TASK_DB_PATH=/var/lib/jarvis/staging/tasks.sqlite3 \
  dotnet /opt/jarvis/staging/current/gateway/Jarvis.Middleware.dll \
  device approve ben /path/to/ben-phone.pem
```

The `deployment-smoke` certificate is for staging tests and must not be installed on the phone. Confirm the project and database path on MI before running the approval command.

## Install and configure

Build and install the APK, open Ben, then use **Settings** to enter MI's reachable HTTPS origin, project, optional server pin, and select the Android client certificate. Tap **Test secure connection** before sending a message. MI currently has a tailnet-only TCP Serve route on port 5187 that forwards to the loopback staging gateway and preserves client TLS. The phone must be joined to the same tailnet and allowed to reach this port.

```sh
flutter pub get
flutter build apk --release
adb install -r build/app/outputs/flutter-apk/app-release.apk
```

On this Mac, Flutter may select Android Studio's Java 25, which fails with the generated Gradle wrapper. Select the installed Java 17 with `flutter config --jdk-dir=/Library/Java/JavaVirtualMachines/openjdk-17.jdk/Contents/Home` before using `flutter build`.
The current release APK uses Flutter's default debug signing key. It is for private device testing; set up a dedicated signing key before publishing or relying on long-term app upgrades.

## Code map

- `lib/src/features/agent/agent_screen.dart`: screen shell and user feedback.
- `lib/src/features/agent/agent_controller.dart`: chat, history, task, upload, and recording state.
- `lib/src/features/agent/agent_widgets.dart`: header, message list, composer, and approval panel.
- `lib/src/mi/mi_client.dart`: app-facing MI API calls and error messages.
- `android/app/src/main/kotlin/dev/sumit/ben/MainActivity.kt`: Android certificate, picker, microphone, and audio platform bridge.
- `android/app/src/main/kotlin/dev/sumit/ben/MiTransport.kt`: mTLS HTTP requests to MI.

The Flutter UI does not hold model or database credentials. MI owns the full conversation transcript, chat titles, and rolling summaries in PostgreSQL. Ben keeps the active conversation ID for API calls. People select chats by title in the Chats menu and can rename them.

## Current behavior

Assistant replies render Markdown, including emphasis, lists, and code blocks. Replies can be selected or copied with the copy button. The chat screen uses a compact composer and shows the latest message at the bottom.


- **Chat:** sends text to `/chat`. Ben stores the returned conversation ID and reloads history on reopen. MI gives the chat a short name from its first user message. The Chats menu lists recent chats by name, and Rename chat changes the name. MI keeps the full transcript and summarizes older turns for the model prompt when needed.
- **Photo or document:** tap the attachment icon in Chat, choose a PNG, JPEG, or PDF up to 10 MB, and optionally enter a question. Ben sends the file through the same mTLS connection to `/chat/vision`. MI runs private OCRia and Mirage analysis, then asks Gemma. Take a camera photo first, then choose it from the picker. Android uploads the bytes as multipart data; the original file is not saved in PostgreSQL. This route is available after MI's conversation database and vision endpoints are configured and deployed.
- **Agent task:** runs the existing task endpoint and shows an approval card when MI requests one.
- **Voice task:** records up to 30 seconds of WAV audio and calls `/voice`; this MI route currently runs an agent task, even for a simple question. Speech playback works when MI returns audio. This route does not add a voice chat turn to the PostgreSQL conversation. MI needs configured STT for transcription and optional TTS for spoken replies.
- **Phone:** opens dialer or message composer after a local confirmation. MI-driven phone action proposals are not implemented yet.

See [MI API map](docs/MI_API_MAP.md). Keep the certificate, `.p12`, keys, and any local server credentials out of Git.

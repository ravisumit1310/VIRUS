# JARVIS CLI

An interactive .NET 10 terminal client for the JARVIS middleware. Plain text sends chat. The local route is the default.

## Install on Mac

Install the .NET 10 SDK, then from this folder run

```bash
dotnet pack -c Release -o artifacts
dotnet tool install Jarvis.Terminal.Cli --tool-path "$HOME/.local/bin" --add-source "$PWD/artifacts" --ignore-failed-sources
export PATH="$HOME/.local/bin:$PATH"
jarvis --version
jarvis configure
jarvis
```

Add the PATH export to your shell profile if needed. Update by packing the new version and using `dotnet tool update` with the same arguments. Uninstall with `dotnet tool uninstall Jarvis.Terminal.Cli --tool-path "$HOME/.local/bin"`.

## Connection

Configure an HTTPS gateway or edge address reachable from your device. Its hostname must match the server certificate. Use an approved project ID and the client certificate and matching private key for that project in PEM format. Provide the server CA PEM when it is not in the system trust store. The client validates the server hostname and chain. Keep private keys outside the repository. The client currently expects an unencrypted PEM private key protected by filesystem permissions. Obtain an approved device identity from the MI administrator. The staging smoke certificate is reserved for server testing.

Settings are saved to `~/.config/jarvis/cli.json` with certificate paths only. Run `jarvis configure` again to change them.

## Use

```text
jarvis
/help
Hello
/model nim
Reply with OK
/model local
/task Request approval for demo.submit with summary Staging check
/status <task-id>
/events <task-id>
/deny <task-id>
/exit
```

Use `/approve <task-id>` to review a pending action and confirm it. The current middleware supports demo tools. NIM requires permission for the configured project. Selecting NIM sends prompts and agent context to the external provider. A task request can take several minutes.

One-shot chat also works with `jarvis "Hello"`. Run `jarvis --help` for help.

## Development

```bash
dotnet build
dotnet run -- --help
```

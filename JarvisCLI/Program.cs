using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;

return await Terminal.Run(args);

record Settings(string Url, string Project, string Certificate, string PrivateKey, string? ServerCa);

static class Terminal
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    static string ConfigPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "jarvis", "cli.json");
    static string Prompt(string text) { Console.Write(text); return Console.ReadLine()?.Trim() ?? ""; }

    public static async Task<int> Run(string[] args)
    {
        if (args.FirstOrDefault() is "--help" or "-h") { Help(); return 0; }
        if (args.FirstOrDefault() == "--version") { Console.WriteLine("jarvis 0.2.0"); return 0; }
        try
        {
            if (args.FirstOrDefault() == "configure")
            {
                var settings = new Settings(Prompt("HTTPS gateway URL: "), Prompt("Project ID: "),
                    Expand(Prompt("Client certificate PEM path: ")), Expand(Prompt("Client private key PEM path: ")),
                    Expand(Prompt("Server CA PEM path (blank for system trust): ")));
                Validate(settings);
                Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
                File.WriteAllText(ConfigPath, JsonSerializer.Serialize(settings, Json));
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(ConfigPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                Console.WriteLine($"Saved {ConfigPath}");
                return 0;
            }
            if (!File.Exists(ConfigPath)) { Console.Error.WriteLine("Run jarvis configure first."); return 1; }
            var config = JsonSerializer.Deserialize<Settings>(File.ReadAllText(ConfigPath), Json)
                ?? throw new InvalidOperationException("Invalid configuration");
            Validate(config);
            using var cert = X509Certificate2.CreateFromPemFile(Expand(config.Certificate), Expand(config.PrivateKey));
            using var ca = string.IsNullOrWhiteSpace(config.ServerCa) ? null : X509Certificate2.CreateFromPem(File.ReadAllText(Expand(config.ServerCa)));
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            handler.ClientCertificates.Add(cert);
            if (ca != null)
            {
                handler.ServerCertificateCustomValidationCallback = (_, server, _, errors) =>
                {
                    if (server == null || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != 0) return false;
                    using var chain = new X509Chain();
                    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                    chain.ChainPolicy.CustomTrustStore.Add(ca);
                    chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    return chain.Build(server);
                };
            }
            using var http = new HttpClient(handler) { BaseAddress = new Uri(config.Url.TrimEnd('/') + "/api/v1/projects/" + Uri.EscapeDataString(config.Project) + "/"), Timeout = TimeSpan.FromMinutes(5) };
            var session = new Session(http);
            if (args.Length > 0) return await session.Command(string.Join(" ", args)) ? 0 : 1;
            Console.WriteLine("========================================\n  J A R V I S   /   TERMINAL  0.2\n========================================\nType /help for commands. Plain text goes to chat.\n");
            while (true)
            {
                if (!Console.IsInputRedirected) Console.Write($"jarvis[{session.Mode}]> ");
                var line = Console.ReadLine();
                if (line == null || line.Trim() == "/exit") break;
                if (string.IsNullOrWhiteSpace(line)) continue;
                try { await session.Command(line.Trim()); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or ArgumentException)
                { Console.Error.WriteLine($"ERROR: {ex.Message}"); }
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Security.Cryptography.CryptographicException or HttpRequestException or TaskCanceledException or JsonException)
        { Console.Error.WriteLine($"ERROR: {ex.Message}"); return 1; }
    }

    static string Expand(string? path) => string.IsNullOrEmpty(path) ? "" :
        path.StartsWith("~/") ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..]) : Path.GetFullPath(path);
    static void Validate(Settings s)
    {
        if (!Uri.TryCreate(s.Url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath != "/")
            throw new ArgumentException("Use an HTTPS base URL without a path or credentials.");
        if (!Regex.IsMatch(s.Project ?? "", @"\A[a-zA-Z0-9_-]{1,64}\z")) throw new ArgumentException("Invalid project ID.");
        if (!File.Exists(Expand(s.Certificate)) || !File.Exists(Expand(s.PrivateKey)) ||
            (!string.IsNullOrEmpty(s.ServerCa) && !File.Exists(Expand(s.ServerCa))))
            throw new ArgumentException("Certificate, key or CA file not found.");
    }
    public static void Help() => Console.WriteLine("""
        jarvis configure     Save connection settings
        jarvis               Start interactive terminal
        jarvis "hello"       Send one chat message
        /help                Show commands
        /model local|nim     Select provider for this session
        /new                 Start a new conversation
        /history             Show the current conversation
        /resume <id>         Continue a saved conversation
        /task <objective>    Create an agent task
        /status <task-id>    Read task
        /events <task-id>    Read task events
        /approve <task-id>   Review and approve a pending action
        /deny <task-id>      Review and deny a pending action
        /exit                End session
        """);
}

sealed class Session(HttpClient http)
{
    public string Mode { get; private set; } = "local";
    private Guid? conversationId;

    async Task<JsonElement> Request(string path, object? body = null)
    {
        using var response = body == null ? await http.GetAsync(path) : await http.PostAsJsonAsync(path, body);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }
    static string Field(JsonElement e, string name) => e.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
    static string Id(string value)
    {
        if (!Guid.TryParse(value, out var id)) throw new ArgumentException("Expected a task UUID.");
        return id.ToString();
    }
    public async Task<bool> Command(string input)
    {
        var parts = input.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var cmd = parts[0];
        var arg = parts.Length > 1 ? parts[1].Trim() : "";
        switch (cmd)
        {
            case "/help": Terminal.Help(); return true;
            case "/exit": return true;
            case "/new": conversationId = null; Console.WriteLine("New conversation."); return true;
            case "/resume":
                conversationId = Guid.Parse(Id(arg));
                Console.WriteLine((await Request("chat/" + conversationId)).ToString()); return true;
            case "/history":
                if (conversationId == null) { Console.WriteLine("No conversation yet."); return true; }
                Console.WriteLine((await Request("chat/" + conversationId)).ToString()); return true;
            case "/model":
                if (arg is not ("local" or "nim")) throw new ArgumentException("Use /model local or /model nim.");
                Mode = arg; Console.WriteLine($"Model route: {Mode}"); return true;
            case "/task":
                if (arg.Length == 0) throw new ArgumentException("Provide an objective.");
                var task = await Request("agent/tasks", new { objective = arg, largeTask = Mode == "nim" });
                Console.WriteLine(task.ToString()); return Field(task, "status") != "failed";
            case "/status": Console.WriteLine((await Request("agent/tasks/" + Id(arg))).ToString()); return true;
            case "/events": Console.WriteLine((await Request("agent/tasks/" + Id(arg) + "/events")).ToString()); return true;
            case "/approve":
            case "/deny":
                var taskId = Id(arg);
                var pending = await Request("agent/tasks/" + taskId);
                if (Field(pending, "status") != "awaiting_approval") throw new InvalidOperationException("Task has no pending approval.");
                var approval = pending.GetProperty("approval");
                Console.WriteLine($"Action: {Field(approval, "name")}\nSummary: {Field(approval, "summary")}");
                var decision = cmd == "/approve" ? "approve" : "deny";
                Console.Write($"Type {decision} to confirm: ");
                if (Console.ReadLine()?.Trim() != decision) { Console.WriteLine("Cancelled."); return false; }
                Console.WriteLine((await Request("approvals/" + Id(Field(approval, "id")), new
                {
                    taskId, payloadSha256 = Field(approval, "hash"), decision
                })).ToString());
                return true;
            default:
                if (input.StartsWith('/')) throw new ArgumentException("Unknown command. Use /help.");
                var reply = await Request("chat", new { message = input, largeTask = Mode == "nim", conversationId });
                conversationId = reply.GetProperty("conversationId").GetGuid();
                Console.WriteLine($"Conversation: {conversationId}");
                Console.WriteLine($"[{Field(reply, "provider")}] {Field(reply, "answer")}");
                return true;
        }
    }
}

using Jarvis.Middleware.Data;
using Jarvis.Middleware.Security;
using Jarvis.Middleware.Services;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using System.Threading.RateLimiting;

var dbPath = Environment.GetEnvironmentVariable("JARVIS_TASK_DB_PATH") ?? "./jarvis_tasks.sqlite3";
if (args.Length > 0 && args[0] == "device")
{
    DeviceAdmin.Run(args, dbPath);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var store = new Store(dbPath);
builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https =>
{
    https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
    https.ClientCertificateValidation = (certificate, _, _) => DeviceCertificate.IsValid(certificate)
        && store.AnyDeviceAllowed(DeviceCertificate.Fingerprint(certificate));
}));
if (builder.Configuration["JARVIS_CONVERSATION_DB"] is { Length: > 0 } conversationConnection)
{
    var database = Npgsql.NpgsqlDataSource.Create(conversationConnection);
    var conversations = new ConversationStore(database);
    conversations.Initialize().GetAwaiter().GetResult();
    builder.Services.AddSingleton(database);
    builder.Services.AddSingleton(conversations);
}
builder.Services.AddControllers();
builder.Services.AddHttpClient("models", client => client.Timeout = Timeout.InfiniteTimeSpan)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    });
builder.Services.AddSingleton(sp => new ModelPool(sp.GetRequiredService<IHttpClientFactory>().CreateClient("models"), builder.Configuration));
builder.Services.AddSingleton<ProviderRouter>();
builder.Services.AddSingleton<ConversationContextBuilder>();
builder.Services.AddSingleton<ConversationCompactor>();
builder.Services.AddSingleton<ConversationService>();
builder.Services.AddHttpClient<VisionService>(client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddHttpClient<Speech>(client => client.Timeout = TimeSpan.FromSeconds(120));
builder.Services.AddSingleton<McpTools>();
builder.Services.AddSingleton(store);
builder.Services.AddSingleton<TaskEngine>();
var projectConcurrency = int.TryParse(builder.Configuration["JARVIS_PROJECT_CONCURRENCY"], out var configuredConcurrency) && configuredConcurrency is > 0 and <= 128 ? configuredConcurrency : 4;
var projectQueue = int.TryParse(builder.Configuration["JARVIS_PROJECT_QUEUE"], out var configuredQueue) && configuredQueue is >= 0 and <= 1024 ? configuredQueue : 8;
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("project", context => RateLimitPartition.GetConcurrencyLimiter(
        context.Request.RouteValues["project"]?.ToString() ?? "unknown",
        _ => new ConcurrencyLimiterOptions { PermitLimit = projectConcurrency, QueueLimit = projectQueue, QueueProcessingOrder = QueueProcessingOrder.OldestFirst }));
});

var app = builder.Build();
_ = app.Services.GetRequiredService<ProviderRouter>();
app.UseRouting();
app.UseMiddleware<DeviceAuthorizationMiddleware>();
app.UseRateLimiter();
app.MapControllers().RequireRateLimiting("project");
app.Run();

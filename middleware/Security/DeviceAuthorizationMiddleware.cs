using Jarvis.Middleware.Data;

namespace Jarvis.Middleware.Security;

public sealed class DeviceAuthorizationMiddleware(RequestDelegate next, ILogger<DeviceAuthorizationMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, Store store)
    {
        var project = context.Request.RouteValues["project"]?.ToString();
        var certificate = context.Connection.ClientCertificate;
        if (!context.Request.IsHttps || certificate is null || !DeviceCertificate.IsValid(certificate)
            || project is null || !store.DeviceAllowed(project, DeviceCertificate.Fingerprint(certificate)))
        {
            logger.LogWarning("Device request rejected for project {Project}", project);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next(context);
    }
}

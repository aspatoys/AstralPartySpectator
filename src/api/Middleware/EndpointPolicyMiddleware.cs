using StandaloneSpectator.Services;
namespace StandaloneSpectator;

public sealed class EndpointPolicyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, EndpointPolicyService policies)
    {
        // Run after authorization so maintenance switches never expose protected operations.
        var path = context.Request.Path.Value ?? "";
        var policy = policies.FindDisabled(path, context.Request.Method);
        if (policy == null && (path == "/" || path.Equals("/index.html", StringComparison.OrdinalIgnoreCase) || path.Equals("/ui/config", StringComparison.OrdinalIgnoreCase)))
        {
            policy = policies.FindDisabled("/", "GET");
        }
        if (policy != null)
        {
            await EndpointPolicyResponse.WriteAsync(context, policy);
            return;
        }
        await next(context);
    }
}

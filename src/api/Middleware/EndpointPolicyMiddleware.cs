using StandaloneSpectator.Services;
namespace StandaloneSpectator;

public sealed class EndpointPolicyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, EndpointPolicyService policies)
    {
        // Run after authorization so maintenance switches never expose protected operations.
        var policy = policies.FindDisabled(context.Request.Path.Value ?? "", context.Request.Method);
        if (policy != null)
        {
            context.Response.StatusCode = policy.StatusCode;
            await context.Response.WriteAsJsonAsync(new { error = "endpoint_disabled", message = policy.Message });
            return;
        }
        await next(context);
    }
}

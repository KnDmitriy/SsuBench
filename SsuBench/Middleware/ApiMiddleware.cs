using System.Security.Claims;
using SsuBench.Contracts;
using SsuBench.Domain;
using SsuBench.Repositories;
using SsuBench.Services;

namespace SsuBench.Middleware;

public sealed class RequestIdMiddleware(RequestDelegate next, ILogger<RequestIdMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var requestId = context.Request.Headers.TryGetValue("X-Request-Id", out var header) && !string.IsNullOrWhiteSpace(header)
            ? header.ToString()
            : Guid.NewGuid().ToString("n");
        context.Items["request_id"] = requestId;
        context.Response.Headers["X-Request-Id"] = requestId;
        logger.LogInformation("HTTP {Method} {Path} request_id={RequestId}", context.Request.Method, context.Request.Path, requestId);
        await next(context);
    }
}

public sealed class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            var requestId = context.Items["request_id"]?.ToString();
            logger.LogError(ex, "Unhandled error request_id={RequestId}", requestId);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new ApiError("internal_error", "Internal server error.", requestId));
        }
    }
}

public sealed class JwtUserMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, JwtTokenService tokens, IUserRepository users)
    {
        var value = context.Request.Headers.Authorization.ToString();
        if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var principal = tokens.Validate(value["Bearer ".Length..].Trim());
            if (principal is not null &&
                long.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            {
                var user = await users.GetByIdAsync(id, context.RequestAborted);
                if (user is not null && (!user.IsBlocked || user.Role == UserRole.Admin))
                {
                    context.User = principal;
                }
            }
        }

        await next(context);
    }
}

public static class HttpContextAuthExtensions
{
    public static bool TryGetUserId(this HttpContext context, out long id)
    {
        var value = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        return long.TryParse(value, out id);
    }

    public static string? Role(this HttpContext context) => context.User.FindFirstValue(ClaimTypes.Role);
}

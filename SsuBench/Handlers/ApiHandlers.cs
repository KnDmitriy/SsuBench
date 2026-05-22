using Microsoft.OpenApi.Models;
using SsuBench.Contracts;
using SsuBench.Domain;
using SsuBench.Middleware;
using SsuBench.Services;

namespace SsuBench.Handlers;

public static class ApiHandlers
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/auth").WithTags("Auth");
        group.MapPost("/register", async (RegisterRequest request, AuthService service, CancellationToken ct) =>
            ToHttp(await service.RegisterAsync(request, ct))).WithName("Register").WithOpenApi();
        group.MapPost("/login", async (LoginRequest request, AuthService service, CancellationToken ct) =>
            ToHttp(await service.LoginAsync(request, ct))).WithName("Login").WithOpenApi();
    }

    public static void MapTaskEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/tasks").WithTags("Tasks");
        group.MapGet("", async (int? page, int? pageSize, TaskService service, CancellationToken ct) =>
        {
            var (p, ps) = NormalizePage(page, pageSize);
            return BusinessRules.IsValidPage(p, ps)
                ? Results.Ok(await service.ListTasksAsync(p, ps, ct))
                : Error("validation_error", "Invalid pagination.", StatusCodes.Status400BadRequest);
        }).WithName("ListTasks").WithOpenApi();

        group.MapPost("", async (HttpContext http, CreateTaskRequest request, TaskService service, CancellationToken ct) =>
        {
            if (!RequireUser(http, out var id, out var role, out var result)) return result;
            return ToHttp(await service.CreateTaskAsync(id, role, request, ct));
        }).WithName("CreateTask").WithOpenApi(WithBearerSecurity).RequireAuthorization();

        group.MapPost("/{taskId:long}/bids", async (HttpContext http, long taskId, CreateBidRequest request, TaskService service, CancellationToken ct) =>
        {
            if (!RequireUser(http, out var id, out var role, out var result)) return result;
            return ToHttp(await service.CreateBidAsync(id, role, taskId, request, ct));
        }).WithName("CreateBid").WithOpenApi(WithBearerSecurity).RequireAuthorization();

        group.MapGet("/{taskId:long}/bids", async (long taskId, int? page, int? pageSize, TaskService service, CancellationToken ct) =>
        {
            var (p, ps) = NormalizePage(page, pageSize);
            return BusinessRules.IsValidPage(p, ps)
                ? Results.Ok(await service.ListBidsAsync(taskId, p, ps, ct))
                : Error("validation_error", "Invalid pagination.", StatusCodes.Status400BadRequest);
        }).WithName("ListBids").WithOpenApi();

        group.MapPost("/{taskId:long}/bids/{bidId:long}/accept", async (HttpContext http, long taskId, long bidId, TaskService service, CancellationToken ct) =>
        {
            if (!RequireUser(http, out var id, out var role, out var result)) return result;
            return ToHttp(await service.AcceptBidAsync(id, role, taskId, bidId, ct));
        }).WithName("AcceptBid").WithOpenApi(WithBearerSecurity).RequireAuthorization();

        group.MapPost("/{taskId:long}/complete", async (HttpContext http, long taskId, TaskService service, CancellationToken ct) =>
        {
            if (!RequireUser(http, out var id, out _, out var result)) return result;
            return ToHttp(await service.CompleteAsync(id, taskId, ct));
        }).WithName("CompleteTask").WithOpenApi(WithBearerSecurity).RequireAuthorization();

        group.MapPost("/{taskId:long}/confirm", async (HttpContext http, long taskId, TaskService service, CancellationToken ct) =>
        {
            if (!RequireUser(http, out var id, out var role, out var result)) return result;
            return ToHttp(await service.ConfirmAsync(id, role, taskId, ct));
        }).WithName("ConfirmTask").WithOpenApi(WithBearerSecurity).RequireAuthorization();

        group.MapPost("/{taskId:long}/cancel", async (HttpContext http, long taskId, TaskService service, CancellationToken ct) =>
        {
            if (!RequireUser(http, out var id, out var role, out var result)) return result;
            return ToHttp(await service.CancelAsync(id, role, taskId, ct));
        }).WithName("CancelTask").WithOpenApi(WithBearerSecurity).RequireAuthorization();
    }

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/admin").WithTags("Admin");
        group.MapGet("/users", async (HttpContext http, int? page, int? pageSize, AdminService service, CancellationToken ct) =>
        {
            if (!RequireAdmin(http, out var result)) return result;
            var (p, ps) = NormalizePage(page, pageSize);
            return BusinessRules.IsValidPage(p, ps) ? Results.Ok(await service.ListUsersAsync(p, ps, ct)) : Error("validation_error", "Invalid pagination.", 400);
        }).WithName("ListUsers").WithOpenApi(WithBearerSecurity).RequireAuthorization();

        group.MapPost("/users/{id:long}/block", async (HttpContext http, long id, AdminService service, CancellationToken ct) =>
        {
            if (!RequireAdmin(http, out var result)) return result;
            return ToHttp(await service.SetBlockedAsync(id, true, ct));
        }).WithName("BlockUser").WithOpenApi(WithBearerSecurity).RequireAuthorization();

        group.MapPost("/users/{id:long}/unblock", async (HttpContext http, long id, AdminService service, CancellationToken ct) =>
        {
            if (!RequireAdmin(http, out var result)) return result;
            return ToHttp(await service.SetBlockedAsync(id, false, ct));
        }).WithName("UnblockUser").WithOpenApi(WithBearerSecurity).RequireAuthorization();

        group.MapGet("/payments", async (HttpContext http, int? page, int? pageSize, AdminService service, CancellationToken ct) =>
        {
            if (!RequireAdmin(http, out var result)) return result;
            var (p, ps) = NormalizePage(page, pageSize);
            return BusinessRules.IsValidPage(p, ps) ? Results.Ok(await service.ListPaymentsAsync(p, ps, ct)) : Error("validation_error", "Invalid pagination.", 400);
        }).WithName("ListPayments").WithOpenApi(WithBearerSecurity).RequireAuthorization();
    }

    private static IResult ToHttp<T>(ServiceResult<T> result) =>
        result.Success ? Results.Ok(result.Value) : Error(result.Code, result.Message, Status(result.Code));

    private static IResult Error(string code, string message, int status) =>
        Results.Json(new ApiError(code, message), statusCode: status);

    private static int Status(string code) => code switch
    {
        "validation_error" => StatusCodes.Status400BadRequest,
        "invalid_credentials" => StatusCodes.Status401Unauthorized,
        "user_blocked" => StatusCodes.Status403Forbidden,
        "forbidden" => StatusCodes.Status403Forbidden,
        "not_found" => StatusCodes.Status404NotFound,
        "email_taken" => StatusCodes.Status409Conflict,
        "conflict" => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest
    };

    private static bool RequireUser(HttpContext http, out long id, out UserRole role, out IResult result)
    {
        id = 0;
        role = default;
        if (!http.TryGetUserId(out id) || !Enum.TryParse(http.Role(), true, out role))
        {
            result = Error("unauthorized", "Authorization: Bearer token is required.", StatusCodes.Status401Unauthorized);
            return false;
        }

        result = Results.Empty;
        return true;
    }

    private static bool RequireAdmin(HttpContext http, out IResult result)
    {
        if (!RequireUser(http, out _, out var role, out result)) return false;
        if (role != UserRole.Admin)
        {
            result = Error("forbidden", "Admin role is required.", StatusCodes.Status403Forbidden);
            return false;
        }

        return true;
    }

    private static OpenApiOperation WithBearerSecurity(OpenApiOperation operation)
    {
        operation.Security = new List<OpenApiSecurityRequirement>
        {
            new()
            {
                [new OpenApiSecurityScheme
                {
                    Reference = new OpenApiReference
                    {
                        Type = ReferenceType.SecurityScheme,
                        Id = "Bearer"
                    }
                }] = Array.Empty<string>()
            }
        };

        return operation;
    }

    private static (int Page, int PageSize) NormalizePage(int? page, int? pageSize) => (page ?? 1, pageSize ?? 20);
}

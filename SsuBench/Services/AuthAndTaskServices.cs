using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using SsuBench.Contracts;
using SsuBench.Domain;
using SsuBench.Repositories;

namespace SsuBench.Services;

public sealed class JwtTokenService(IConfiguration configuration)
{
    private readonly string _issuer = configuration["Jwt:Issuer"] ?? "SsuBench";
    private readonly string _secret = configuration["Jwt:Secret"] ?? throw new InvalidOperationException("Jwt:Secret is not configured.");

    public string Create(User user)
    {
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["sub"] = user.Id.ToString(),
            ["email"] = user.Email,
            ["role"] = user.Role.ToString().ToLowerInvariant(),
            ["iss"] = _issuer,
            ["exp"] = DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds()
        }));
        var signature = Sign($"{header}.{payload}");
        return $"{header}.{payload}.{signature}";
    }

    public ClaimsPrincipal? Validate(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign($"{parts[0]}.{parts[1]}")), Encoding.ASCII.GetBytes(parts[2])))
        {
            return null;
        }

        using var document = JsonDocument.Parse(Base64UrlDecode(parts[1]));
        var root = document.RootElement;
        if (!root.TryGetProperty("exp", out var exp) || DateTimeOffset.FromUnixTimeSeconds(exp.GetInt64()) < DateTimeOffset.UtcNow)
        {
            return null;
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, root.GetProperty("sub").GetString()!),
            new Claim(ClaimTypes.Email, root.GetProperty("email").GetString()!),
            new Claim(ClaimTypes.Role, root.GetProperty("role").GetString()!)
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    private string Sign(string input)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_secret));
        return Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes(input)));
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        return Convert.FromBase64String(padded);
    }
}

public sealed class AuthService(IUserRepository users, JwtTokenService tokens, IConfiguration configuration)
{
    public async Task<ServiceResult<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        if (!ValidateEmail(request.Email) || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            return ServiceResult<AuthResponse>.Fail("validation_error", "Email is invalid or password is shorter than 8 characters.");
        if (!Enum.TryParse<UserRole>(request.Role, true, out var role))
            return ServiceResult<AuthResponse>.Fail("validation_error", "Role must be customer, executor or admin.");
        if (role == UserRole.Admin && !IsValidAdminSecret(request.AdminSecret))
            return ServiceResult<AuthResponse>.Fail("forbidden", "Admin registration secret is invalid.");
        if (await users.GetByEmailAsync(request.Email, cancellationToken) is not null)
            return ServiceResult<AuthResponse>.Fail("email_taken", "Email is already registered.");

        var balance = role is UserRole.Customer or UserRole.Admin ? 1000 : 0;
        try
        {
            var user = await users.CreateAsync(request.Email.Trim(), BCrypt.Net.BCrypt.HashPassword(request.Password), role, balance, cancellationToken);
            return ServiceResult<AuthResponse>.Ok(new AuthResponse(tokens.Create(user), user.ToResponse()));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return ServiceResult<AuthResponse>.Fail("email_taken", "Email is already registered.");
        }
    }

    public async Task<ServiceResult<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await users.GetByEmailAsync(request.Email, cancellationToken);
        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            return ServiceResult<AuthResponse>.Fail("invalid_credentials", "Invalid email or password.");
        if (user.IsBlocked)
            return ServiceResult<AuthResponse>.Fail("user_blocked", "User is blocked.");
        return ServiceResult<AuthResponse>.Ok(new AuthResponse(tokens.Create(user), user.ToResponse()));
    }

    private bool IsValidAdminSecret(string? secret)
    {
        var configured = configuration["Admin:RegistrationSecret"];
        return !string.IsNullOrWhiteSpace(configured) &&
               !string.IsNullOrWhiteSpace(secret) &&
               CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(configured), Encoding.UTF8.GetBytes(secret));
    }

    private static bool ValidateEmail(string? email) => !string.IsNullOrWhiteSpace(email) && email.Contains('@') && email.Length <= 320;
}

public sealed class TaskService(ITaskRepository tasks, IBidRepository bids, IUserRepository users)
{
    public async Task<ServiceResult<TaskResponse>> CreateTaskAsync(long userId, UserRole role, CreateTaskRequest request, CancellationToken cancellationToken)
    {
        if (!BusinessRules.CanCreateTask(role))
            return ServiceResult<TaskResponse>.Fail("forbidden", "Only customers can create tasks.");
        var title = request.Title?.Trim();
        var description = request.Description?.Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200 ||
            string.IsNullOrWhiteSpace(description) || description.Length > 4000 ||
            request.Price <= 0)
            return ServiceResult<TaskResponse>.Fail("validation_error", "Title must be 1-200 characters, description 1-4000 characters, and price must be positive.");
        var task = await tasks.CreateAsync(userId, title, description, request.Price, cancellationToken);
        return ServiceResult<TaskResponse>.Ok(task.ToResponse());
    }

    public async Task<Page<TaskResponse>> ListTasksAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var items = await tasks.ListAsync(page, pageSize, cancellationToken);
        return new Page<TaskResponse>(items.Select(x => x.ToResponse()).ToArray(), page, pageSize, await tasks.CountAsync(cancellationToken));
    }

    public async Task<ServiceResult<BidResponse>> CreateBidAsync(long userId, UserRole role, long taskId, CreateBidRequest request, CancellationToken cancellationToken)
    {
        var user = await users.GetByIdAsync(userId, cancellationToken);
        var task = await tasks.GetByIdAsync(taskId, cancellationToken);
        if (user is null || user.IsBlocked || task is null)
            return ServiceResult<BidResponse>.Fail("not_found", "Task or user not found.");
        if (!BusinessRules.CanPlaceBid(role, task, userId))
            return ServiceResult<BidResponse>.Fail("forbidden", "Only executors can bid on published tasks created by another user.");
        var message = request.Message?.Trim();
        if (string.IsNullOrWhiteSpace(message) || message.Length > 2000)
            return ServiceResult<BidResponse>.Fail("validation_error", "Message must be 1-2000 characters.");
        try
        {
            var bid = await bids.CreateAsync(taskId, userId, message, cancellationToken);
            return ServiceResult<BidResponse>.Ok(bid.ToResponse());
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return ServiceResult<BidResponse>.Fail("conflict", "Executor has already placed a bid on this task.");
        }
    }

    public async Task<ServiceResult<TaskResponse>> AcceptBidAsync(long userId, UserRole role, long taskId, long bidId, CancellationToken cancellationToken)
    {
        var task = await tasks.GetByIdAsync(taskId, cancellationToken);
        var bid = await bids.GetByIdAsync(bidId, cancellationToken);
        if (task is null || bid is null || bid.TaskId != taskId)
            return ServiceResult<TaskResponse>.Fail("not_found", "Task or bid not found.");
        if (!BusinessRules.CanAcceptBid(role, task, userId))
            return ServiceResult<TaskResponse>.Fail("forbidden", "Only the customer can accept a bid on a published task.");
        if (!await tasks.SelectExecutorAsync(taskId, bidId, bid.ExecutorId, cancellationToken))
            return ServiceResult<TaskResponse>.Fail("conflict", "Bid cannot be accepted.");
        return ServiceResult<TaskResponse>.Ok((await tasks.GetByIdAsync(taskId, cancellationToken))!.ToResponse());
    }

    public async Task<ServiceResult<TaskResponse>> CompleteAsync(long userId, long taskId, CancellationToken cancellationToken)
    {
        if (!await tasks.MarkCompletedAsync(taskId, userId, cancellationToken))
            return ServiceResult<TaskResponse>.Fail("forbidden", "Only the selected executor can complete an assigned task.");
        return ServiceResult<TaskResponse>.Ok((await tasks.GetByIdAsync(taskId, cancellationToken))!.ToResponse());
    }

    public async Task<ServiceResult<PaymentResponse>> ConfirmAsync(long userId, UserRole role, long taskId, CancellationToken cancellationToken)
    {
        var payment = await tasks.ConfirmCompletionAsync(taskId, userId, role == UserRole.Admin, cancellationToken);
        return payment is null
            ? ServiceResult<PaymentResponse>.Fail("conflict", "Completion cannot be confirmed. Check task status, access and customer balance.")
            : ServiceResult<PaymentResponse>.Ok(payment.ToResponse());
    }

    public async Task<ServiceResult<TaskResponse>> CancelAsync(long userId, UserRole role, long taskId, CancellationToken cancellationToken)
    {
        if (!await tasks.CancelAsync(taskId, userId, role == UserRole.Admin, cancellationToken))
            return ServiceResult<TaskResponse>.Fail("conflict", "Task cannot be cancelled.");
        return ServiceResult<TaskResponse>.Ok((await tasks.GetByIdAsync(taskId, cancellationToken))!.ToResponse());
    }

    public async Task<Page<BidResponse>> ListBidsAsync(long taskId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var items = await bids.ListByTaskAsync(taskId, page, pageSize, cancellationToken);
        return new Page<BidResponse>(items.Select(x => x.ToResponse()).ToArray(), page, pageSize, await bids.CountByTaskAsync(taskId, cancellationToken));
    }
}

public sealed class AdminService(IUserRepository users, IPaymentRepository payments)
{
    public async Task<Page<UserResponse>> ListUsersAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var items = await users.ListAsync(page, pageSize, cancellationToken);
        return new Page<UserResponse>(items.Select(x => x.ToResponse()).ToArray(), page, pageSize, await users.CountAsync(cancellationToken));
    }

    public async Task<ServiceResult<UserResponse>> SetBlockedAsync(long id, bool blocked, CancellationToken cancellationToken)
    {
        if (!await users.SetBlockedAsync(id, blocked, cancellationToken))
            return ServiceResult<UserResponse>.Fail("not_found", "User not found.");
        return ServiceResult<UserResponse>.Ok((await users.GetByIdAsync(id, cancellationToken))!.ToResponse());
    }

    public async Task<Page<PaymentResponse>> ListPaymentsAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var items = await payments.ListAsync(page, pageSize, cancellationToken);
        return new Page<PaymentResponse>(items.Select(x => x.ToResponse()).ToArray(), page, pageSize, await payments.CountAsync(cancellationToken));
    }
}

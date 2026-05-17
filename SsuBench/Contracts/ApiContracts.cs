using SsuBench.Domain;

namespace SsuBench.Contracts;

public sealed record ApiError(string Code, string Message, string? RequestId = null);
public sealed record Page<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int Total);
public sealed record RegisterRequest(string Email, string Password, string Role, string? AdminSecret = null);
public sealed record LoginRequest(string Email, string Password);
public sealed record AuthResponse(string Token, UserResponse User);
public sealed record UserResponse(long Id, string Email, string Role, int Balance, bool IsBlocked);
public sealed record CreateTaskRequest(string Title, string Description, int Price);
public sealed record TaskResponse(long Id, long CustomerId, long? SelectedExecutorId, string Title, string Description, int Price, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public sealed record CreateBidRequest(string Message);
public sealed record BidResponse(long Id, long TaskId, long ExecutorId, string Message, string Status, DateTimeOffset CreatedAt);
public sealed record PaymentResponse(long Id, long TaskId, long CustomerId, long ExecutorId, int Amount, DateTimeOffset CreatedAt);

public static class ContractMapping
{
    public static UserResponse ToResponse(this User user) =>
        new(user.Id, user.Email, user.Role.ToString().ToLowerInvariant(), user.Balance, user.IsBlocked);

    public static TaskResponse ToResponse(this WorkTask task) =>
        new(task.Id, task.CustomerId, task.SelectedExecutorId, task.Title, task.Description, task.Price,
            task.Status.ToString().ToLowerInvariant(), task.CreatedAt, task.UpdatedAt);

    public static BidResponse ToResponse(this Bid bid) =>
        new(bid.Id, bid.TaskId, bid.ExecutorId, bid.Message, bid.Status.ToString().ToLowerInvariant(), bid.CreatedAt);

    public static PaymentResponse ToResponse(this Payment payment) =>
        new(payment.Id, payment.TaskId, payment.CustomerId, payment.ExecutorId, payment.Amount, payment.CreatedAt);
}

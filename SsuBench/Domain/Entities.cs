namespace SsuBench.Domain;

public enum UserRole
{
    Customer,
    Executor,
    Admin
}

public enum TaskStatus
{
    Draft,
    Published,
    Assigned,
    Completed,
    Confirmed,
    Cancelled
}

public enum BidStatus
{
    Pending,
    Accepted,
    Rejected
}

public sealed record User(
    long Id,
    string Email,
    string PasswordHash,
    UserRole Role,
    int Balance,
    bool IsBlocked,
    DateTimeOffset CreatedAt);

public sealed record WorkTask(
    long Id,
    long CustomerId,
    long? SelectedExecutorId,
    string Title,
    string Description,
    int Price,
    TaskStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record Bid(
    long Id,
    long TaskId,
    long ExecutorId,
    string Message,
    BidStatus Status,
    DateTimeOffset CreatedAt);

public sealed record Payment(
    long Id,
    long TaskId,
    long CustomerId,
    long ExecutorId,
    int Amount,
    DateTimeOffset CreatedAt);

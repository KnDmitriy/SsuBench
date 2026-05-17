namespace SsuBench.Domain;

public static class BusinessRules
{
    public static bool IsAdmin(UserRole role) => role == UserRole.Admin;

    public static bool CanCreateTask(UserRole role) => role is UserRole.Customer or UserRole.Admin;

    public static bool CanPlaceBid(UserRole role, WorkTask task, long userId) =>
        role == UserRole.Executor && task.Status == TaskStatus.Published && task.CustomerId != userId;

    public static bool CanAcceptBid(UserRole role, WorkTask task, long customerId) =>
        (role == UserRole.Admin || task.CustomerId == customerId) && task.Status == TaskStatus.Published;

    public static bool CanMarkCompleted(WorkTask task, long executorId) =>
        task.Status == TaskStatus.Assigned && task.SelectedExecutorId == executorId;

    public static bool CanConfirmCompletion(UserRole role, WorkTask task, long customerId) =>
        (role == UserRole.Admin || task.CustomerId == customerId) && task.Status == TaskStatus.Completed;

    public static bool CanCancel(UserRole role, WorkTask task, long customerId) =>
        (role == UserRole.Admin || task.CustomerId == customerId) &&
        task.Status is not TaskStatus.Completed and not TaskStatus.Confirmed and not TaskStatus.Cancelled;

    public static bool HasEnoughBalance(int balance, int price) => balance >= price;

    public static bool IsValidPage(int page, int pageSize) => page > 0 && pageSize is > 0 and <= 100;
}

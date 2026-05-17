using SsuBench.Domain;
using Xunit;
using DomainTaskStatus = SsuBench.Domain.TaskStatus;

namespace SsuBench.Tests;

public sealed class BusinessRulesTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void Customer_can_create_task() =>
        Assert.True(BusinessRules.CanCreateTask(UserRole.Customer));

    [Fact]
    public void Executor_cannot_create_task() =>
        Assert.False(BusinessRules.CanCreateTask(UserRole.Executor));

    [Fact]
    public void Executor_can_bid_on_published_task_created_by_another_user()
    {
        var task = Task(status: DomainTaskStatus.Published, customerId: 1);
        Assert.True(BusinessRules.CanPlaceBid(UserRole.Executor, task, 2));
    }

    [Fact]
    public void Customer_cannot_bid_on_task()
    {
        var task = Task(status: DomainTaskStatus.Published, customerId: 1);
        Assert.False(BusinessRules.CanPlaceBid(UserRole.Customer, task, 2));
    }

    [Fact]
    public void Executor_cannot_bid_on_own_task()
    {
        var task = Task(status: DomainTaskStatus.Published, customerId: 2);
        Assert.False(BusinessRules.CanPlaceBid(UserRole.Executor, task, 2));
    }

    [Fact]
    public void Customer_can_accept_bid_on_own_published_task()
    {
        var task = Task(status: DomainTaskStatus.Published, customerId: 10);
        Assert.True(BusinessRules.CanAcceptBid(UserRole.Customer, task, 10));
    }

    [Fact]
    public void Another_customer_cannot_accept_bid()
    {
        var task = Task(status: DomainTaskStatus.Published, customerId: 10);
        Assert.False(BusinessRules.CanAcceptBid(UserRole.Customer, task, 11));
    }

    [Fact]
    public void Only_selected_executor_can_mark_completed()
    {
        var task = Task(status: DomainTaskStatus.Assigned, selectedExecutorId: 5);
        Assert.True(BusinessRules.CanMarkCompleted(task, 5));
        Assert.False(BusinessRules.CanMarkCompleted(task, 6));
    }

    [Fact]
    public void Customer_can_confirm_completed_task()
    {
        var task = Task(status: DomainTaskStatus.Completed, customerId: 7);
        Assert.True(BusinessRules.CanConfirmCompletion(UserRole.Customer, task, 7));
    }

    [Fact]
    public void Confirmation_requires_completed_status()
    {
        var task = Task(status: DomainTaskStatus.Assigned, customerId: 7);
        Assert.False(BusinessRules.CanConfirmCompletion(UserRole.Customer, task, 7));
    }

    [Fact]
    public void Completed_task_cannot_be_cancelled()
    {
        var task = Task(status: DomainTaskStatus.Completed, customerId: 1);
        Assert.False(BusinessRules.CanCancel(UserRole.Customer, task, 1));
    }

    [Fact]
    public void Payment_requires_enough_customer_balance()
    {
        Assert.True(BusinessRules.HasEnoughBalance(100, 100));
        Assert.False(BusinessRules.HasEnoughBalance(99, 100));
    }

    [Fact]
    public void Pagination_rejects_zero_and_huge_page_size()
    {
        Assert.False(BusinessRules.IsValidPage(0, 20));
        Assert.False(BusinessRules.IsValidPage(1, 101));
        Assert.True(BusinessRules.IsValidPage(1, 100));
    }

    [Fact]
    public void Admin_has_admin_role()
    {
        Assert.True(BusinessRules.IsAdmin(UserRole.Admin));
        Assert.False(BusinessRules.IsAdmin(UserRole.Executor));
    }

    private static WorkTask Task(DomainTaskStatus status, long customerId = 1, long? selectedExecutorId = null) =>
        new(1, customerId, selectedExecutorId, "Title", "Description", 100, status, Now, Now);
}

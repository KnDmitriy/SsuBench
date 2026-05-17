using Npgsql;
using SsuBench.Data;
using SsuBench.Domain;
using DomainTaskStatus = SsuBench.Domain.TaskStatus;

namespace SsuBench.Repositories;

public sealed class TaskRepository(DbConnectionFactory db) : ITaskRepository
{
    public async Task<WorkTask?> GetByIdAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(TaskSelect + " where id=@id", connection);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadTask(reader) : null;
    }

    public async Task<WorkTask> CreateAsync(long customerId, string title, string description, int price, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("""
            insert into tasks(customer_id,title,description,price,status)
            values(@customer_id,@title,@description,@price,'published')
            returning id,customer_id,selected_executor_id,title,description,price,status,created_at,updated_at
            """, connection);
        cmd.Parameters.AddWithValue("customer_id", customerId);
        cmd.Parameters.AddWithValue("title", title);
        cmd.Parameters.AddWithValue("description", description);
        cmd.Parameters.AddWithValue("price", price);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return ReadTask(reader);
    }

    public async Task<IReadOnlyList<WorkTask>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(TaskSelect + " order by id desc limit @limit offset @offset", connection);
        cmd.Parameters.AddWithValue("limit", pageSize);
        cmd.Parameters.AddWithValue("offset", (page - 1) * pageSize);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var tasks = new List<WorkTask>();
        while (await reader.ReadAsync(cancellationToken)) tasks.Add(ReadTask(reader));
        return tasks;
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select count(*) from tasks", connection);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<bool> SelectExecutorAsync(long taskId, long bidId, long executorId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);
        await using var taskCmd = new NpgsqlCommand("update tasks set selected_executor_id=@executor_id,status='assigned',updated_at=now() where id=@task_id and status='published'", connection, tx);
        taskCmd.Parameters.AddWithValue("task_id", taskId);
        taskCmd.Parameters.AddWithValue("executor_id", executorId);
        if (await taskCmd.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }

        await using var acceptCmd = new NpgsqlCommand("update bids set status='accepted' where id=@bid_id and task_id=@task_id and executor_id=@executor_id and status='pending'", connection, tx);
        acceptCmd.Parameters.AddWithValue("bid_id", bidId);
        acceptCmd.Parameters.AddWithValue("task_id", taskId);
        acceptCmd.Parameters.AddWithValue("executor_id", executorId);
        if (await acceptCmd.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }

        await using var rejectCmd = new NpgsqlCommand("update bids set status='rejected' where task_id=@task_id and id<>@bid_id and status='pending'", connection, tx);
        rejectCmd.Parameters.AddWithValue("task_id", taskId);
        rejectCmd.Parameters.AddWithValue("bid_id", bidId);
        await rejectCmd.ExecuteNonQueryAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> MarkCompletedAsync(long taskId, long executorId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("update tasks set status='completed',updated_at=now() where id=@task_id and selected_executor_id=@executor_id and status='assigned'", connection);
        cmd.Parameters.AddWithValue("task_id", taskId);
        cmd.Parameters.AddWithValue("executor_id", executorId);
        return await cmd.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<Payment?> ConfirmCompletionAsync(long taskId, long confirmerId, bool isAdmin, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);

        await using var taskCmd = new NpgsqlCommand(TaskSelect + " where id=@task_id for update", connection, tx);
        taskCmd.Parameters.AddWithValue("task_id", taskId);
        WorkTask? task;
        await using (var reader = await taskCmd.ExecuteReaderAsync(cancellationToken))
        {
            task = await reader.ReadAsync(cancellationToken) ? ReadTask(reader) : null;
        }

        if (task is null || task.Status != DomainTaskStatus.Completed || (!isAdmin && task.CustomerId != confirmerId) || task.SelectedExecutorId is null)
        {
            await tx.RollbackAsync(cancellationToken);
            return null;
        }

        await using var customerCmd = new NpgsqlCommand("select balance from users where id=@id for update", connection, tx);
        customerCmd.Parameters.AddWithValue("id", task.CustomerId);
        var balance = Convert.ToInt32(await customerCmd.ExecuteScalarAsync(cancellationToken));
        if (!BusinessRules.HasEnoughBalance(balance, task.Price))
        {
            await tx.RollbackAsync(cancellationToken);
            return null;
        }

        await using var debitCmd = new NpgsqlCommand("update users set balance=balance-@amount where id=@id", connection, tx);
        debitCmd.Parameters.AddWithValue("amount", task.Price);
        debitCmd.Parameters.AddWithValue("id", task.CustomerId);
        await debitCmd.ExecuteNonQueryAsync(cancellationToken);

        await using var creditCmd = new NpgsqlCommand("update users set balance=balance+@amount where id=@id", connection, tx);
        creditCmd.Parameters.AddWithValue("amount", task.Price);
        creditCmd.Parameters.AddWithValue("id", task.SelectedExecutorId.Value);
        await creditCmd.ExecuteNonQueryAsync(cancellationToken);

        await using var updateTaskCmd = new NpgsqlCommand("update tasks set status='confirmed',updated_at=now() where id=@task_id", connection, tx);
        updateTaskCmd.Parameters.AddWithValue("task_id", taskId);
        await updateTaskCmd.ExecuteNonQueryAsync(cancellationToken);

        await using var paymentCmd = new NpgsqlCommand("""
            insert into payments(task_id,customer_id,executor_id,amount)
            values(@task_id,@customer_id,@executor_id,@amount)
            returning id,task_id,customer_id,executor_id,amount,created_at
            """, connection, tx);
        paymentCmd.Parameters.AddWithValue("task_id", task.Id);
        paymentCmd.Parameters.AddWithValue("customer_id", task.CustomerId);
        paymentCmd.Parameters.AddWithValue("executor_id", task.SelectedExecutorId.Value);
        paymentCmd.Parameters.AddWithValue("amount", task.Price);

        Payment payment;
        await using (var reader = await paymentCmd.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            payment = PaymentRepository.ReadPayment(reader);
        }

        await tx.CommitAsync(cancellationToken);
        return payment;
    }

    public async Task<bool> CancelAsync(long taskId, long requesterId, bool isAdmin, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        var sql = isAdmin
            ? "update tasks set status='cancelled',updated_at=now() where id=@task_id and status not in ('completed','confirmed','cancelled')"
            : "update tasks set status='cancelled',updated_at=now() where id=@task_id and customer_id=@requester_id and status not in ('completed','confirmed','cancelled')";
        await using var cmd = new NpgsqlCommand(sql, connection);
        cmd.Parameters.AddWithValue("task_id", taskId);
        cmd.Parameters.AddWithValue("requester_id", requesterId);
        return await cmd.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private const string TaskSelect = "select id,customer_id,selected_executor_id,title,description,price,status,created_at,updated_at from tasks";

    private static WorkTask ReadTask(NpgsqlDataReader reader) => new(
        Convert.ToInt64(reader.GetValue(0)),
        Convert.ToInt64(reader.GetValue(1)),
        reader.IsDBNull(2) ? null : Convert.ToInt64(reader.GetValue(2)),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetInt32(5),
        Enum.Parse<DomainTaskStatus>(reader.GetString(6), true),
        reader.GetFieldValue<DateTimeOffset>(7),
        reader.GetFieldValue<DateTimeOffset>(8));
}

public sealed class PaymentRepository(DbConnectionFactory db) : IPaymentRepository
{
    public async Task<IReadOnlyList<Payment>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select id,task_id,customer_id,executor_id,amount,created_at from payments order by id desc limit @limit offset @offset", connection);
        cmd.Parameters.AddWithValue("limit", pageSize);
        cmd.Parameters.AddWithValue("offset", (page - 1) * pageSize);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var payments = new List<Payment>();
        while (await reader.ReadAsync(cancellationToken)) payments.Add(ReadPayment(reader));
        return payments;
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select count(*) from payments", connection);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    public static Payment ReadPayment(NpgsqlDataReader reader) => new(
        Convert.ToInt64(reader.GetValue(0)),
        Convert.ToInt64(reader.GetValue(1)),
        Convert.ToInt64(reader.GetValue(2)),
        Convert.ToInt64(reader.GetValue(3)),
        reader.GetInt32(4),
        reader.GetFieldValue<DateTimeOffset>(5));
}

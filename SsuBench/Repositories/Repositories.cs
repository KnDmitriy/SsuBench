using Npgsql;
using SsuBench.Data;
using SsuBench.Domain;

namespace SsuBench.Repositories;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken);
    Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken);
    Task<User> CreateAsync(string email, string passwordHash, UserRole role, int balance, CancellationToken cancellationToken);
    Task<IReadOnlyList<User>> ListAsync(int page, int pageSize, CancellationToken cancellationToken);
    Task<int> CountAsync(CancellationToken cancellationToken);
    Task<bool> SetBlockedAsync(long id, bool blocked, CancellationToken cancellationToken);
}

public interface ITaskRepository
{
    Task<WorkTask?> GetByIdAsync(long id, CancellationToken cancellationToken);
    Task<WorkTask> CreateAsync(long customerId, string title, string description, int price, CancellationToken cancellationToken);
    Task<IReadOnlyList<WorkTask>> ListAsync(int page, int pageSize, CancellationToken cancellationToken);
    Task<int> CountAsync(CancellationToken cancellationToken);
    Task<bool> SelectExecutorAsync(long taskId, long bidId, long executorId, CancellationToken cancellationToken);
    Task<bool> MarkCompletedAsync(long taskId, long executorId, CancellationToken cancellationToken);
    Task<Payment?> ConfirmCompletionAsync(long taskId, long confirmerId, bool isAdmin, CancellationToken cancellationToken);
    Task<bool> CancelAsync(long taskId, long requesterId, bool isAdmin, CancellationToken cancellationToken);
}

public interface IBidRepository
{
    Task<Bid?> GetByIdAsync(long id, CancellationToken cancellationToken);
    Task<Bid> CreateAsync(long taskId, long executorId, string message, CancellationToken cancellationToken);
    Task<IReadOnlyList<Bid>> ListByTaskAsync(long taskId, int page, int pageSize, CancellationToken cancellationToken);
    Task<int> CountByTaskAsync(long taskId, CancellationToken cancellationToken);
}

public interface IPaymentRepository
{
    Task<IReadOnlyList<Payment>> ListAsync(int page, int pageSize, CancellationToken cancellationToken);
    Task<int> CountAsync(CancellationToken cancellationToken);
}

public sealed class UserRepository(DbConnectionFactory db) : IUserRepository
{
    public async Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select id,email,password_hash,role,balance,is_blocked,created_at from users where id=@id", connection);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadUser(reader) : null;
    }

    public async Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select id,email,password_hash,role,balance,is_blocked,created_at from users where lower(email)=lower(@email)", connection);
        cmd.Parameters.AddWithValue("email", email);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadUser(reader) : null;
    }

    public async Task<User> CreateAsync(string email, string passwordHash, UserRole role, int balance, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("""
            insert into users(email,password_hash,role,balance)
            values(@email,@password_hash,@role,@balance)
            returning id,email,password_hash,role,balance,is_blocked,created_at
            """, connection);
        cmd.Parameters.AddWithValue("email", email);
        cmd.Parameters.AddWithValue("password_hash", passwordHash);
        cmd.Parameters.AddWithValue("role", role.ToString().ToLowerInvariant());
        cmd.Parameters.AddWithValue("balance", balance);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return ReadUser(reader);
    }

    public async Task<IReadOnlyList<User>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select id,email,password_hash,role,balance,is_blocked,created_at from users order by id limit @limit offset @offset", connection);
        cmd.Parameters.AddWithValue("limit", pageSize);
        cmd.Parameters.AddWithValue("offset", (page - 1) * pageSize);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var users = new List<User>();
        while (await reader.ReadAsync(cancellationToken)) users.Add(ReadUser(reader));
        return users;
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select count(*) from users", connection);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<bool> SetBlockedAsync(long id, bool blocked, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("update users set is_blocked=@blocked where id=@id", connection);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("blocked", blocked);
        return await cmd.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static User ReadUser(NpgsqlDataReader reader) => new(
        Convert.ToInt64(reader.GetValue(0)),
        reader.GetString(1),
        reader.GetString(2),
        Enum.Parse<UserRole>(reader.GetString(3), true),
        reader.GetInt32(4),
        reader.GetBoolean(5),
        reader.GetFieldValue<DateTimeOffset>(6));
}

public sealed class BidRepository(DbConnectionFactory db) : IBidRepository
{
    public async Task<Bid?> GetByIdAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select id,task_id,executor_id,message,status,created_at from bids where id=@id", connection);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadBid(reader) : null;
    }

    public async Task<Bid> CreateAsync(long taskId, long executorId, string message, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("""
            insert into bids(task_id,executor_id,message)
            values(@task_id,@executor_id,@message)
            returning id,task_id,executor_id,message,status,created_at
            """, connection);
        cmd.Parameters.AddWithValue("task_id", taskId);
        cmd.Parameters.AddWithValue("executor_id", executorId);
        cmd.Parameters.AddWithValue("message", message);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return ReadBid(reader);
    }

    public async Task<IReadOnlyList<Bid>> ListByTaskAsync(long taskId, int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select id,task_id,executor_id,message,status,created_at from bids where task_id=@task_id order by id limit @limit offset @offset", connection);
        cmd.Parameters.AddWithValue("task_id", taskId);
        cmd.Parameters.AddWithValue("limit", pageSize);
        cmd.Parameters.AddWithValue("offset", (page - 1) * pageSize);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var bids = new List<Bid>();
        while (await reader.ReadAsync(cancellationToken)) bids.Add(ReadBid(reader));
        return bids;
    }

    public async Task<int> CountByTaskAsync(long taskId, CancellationToken cancellationToken)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand("select count(*) from bids where task_id=@task_id", connection);
        cmd.Parameters.AddWithValue("task_id", taskId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    private static Bid ReadBid(NpgsqlDataReader reader) => new(
        Convert.ToInt64(reader.GetValue(0)),
        Convert.ToInt64(reader.GetValue(1)),
        Convert.ToInt64(reader.GetValue(2)),
        reader.GetString(3),
        Enum.Parse<BidStatus>(reader.GetString(4), true),
        reader.GetFieldValue<DateTimeOffset>(5));
}

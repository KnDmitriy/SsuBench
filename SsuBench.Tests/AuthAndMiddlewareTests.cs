using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using SsuBench.Contracts;
using SsuBench.Domain;
using SsuBench.Middleware;
using SsuBench.Repositories;
using SsuBench.Services;
using Xunit;

namespace SsuBench.Tests;

public sealed class AuthAndMiddlewareTests
{
    [Fact]
    public async Task Admin_registration_requires_configured_secret()
    {
        var service = AuthService(adminSecret: "secret");

        var result = await service.RegisterAsync(
            new RegisterRequest("admin@example.com", "Password123!", "admin", "wrong"),
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("forbidden", result.Code);
    }

    [Fact]
    public async Task Admin_registration_succeeds_with_configured_secret()
    {
        var service = AuthService(adminSecret: "secret");

        var result = await service.RegisterAsync(
            new RegisterRequest("admin@example.com", "Password123!", "admin", "secret"),
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("admin", result.Value!.User.Role);
    }

    [Fact]
    public async Task Jwt_middleware_rejects_blocked_admin()
    {
        var user = User(role: UserRole.Admin, isBlocked: true);
        var tokenService = TokenService();
        var token = tokenService.Create(user);
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = $"Bearer {token}";
        var wasCalled = false;
        var middleware = new JwtUserMiddleware(_ =>
        {
            wasCalled = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, tokenService, new FakeUserRepository(user));

        Assert.True(wasCalled);
        Assert.False(context.User.Identity?.IsAuthenticated);
    }

    private static AuthService AuthService(string adminSecret)
    {
        var users = new FakeUserRepository();
        var configuration = Configuration(adminSecret);
        return new AuthService(users, new JwtTokenService(configuration), configuration);
    }

    private static JwtTokenService TokenService() => new(Configuration("secret"));

    private static IConfiguration Configuration(string adminSecret) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "SsuBench.Tests",
                ["Jwt:Secret"] = "test-secret-at-least-32-characters",
                ["Admin:RegistrationSecret"] = adminSecret
            })
            .Build();

    private static User User(UserRole role, bool isBlocked = false) =>
        new(1, "user@example.com", BCrypt.Net.BCrypt.HashPassword("Password123!"), role, 1000, isBlocked, DateTimeOffset.UtcNow);

    private sealed class FakeUserRepository(User? existingUser = null) : IUserRepository
    {
        private User? _user = existingUser;

        public Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken) =>
            Task.FromResult(_user?.Id == id ? _user : null);

        public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken) =>
            Task.FromResult(_user is not null && string.Equals(_user.Email, email, StringComparison.OrdinalIgnoreCase) ? _user : null);

        public Task<User> CreateAsync(string email, string passwordHash, UserRole role, int balance, CancellationToken cancellationToken)
        {
            _user = new User(1, email, passwordHash, role, balance, false, DateTimeOffset.UtcNow);
            return Task.FromResult(_user);
        }

        public Task<IReadOnlyList<User>> ListAsync(int page, int pageSize, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<User>>(_user is null ? [] : [_user]);

        public Task<int> CountAsync(CancellationToken cancellationToken) =>
            Task.FromResult(_user is null ? 0 : 1);

        public Task<bool> SetBlockedAsync(long id, bool blocked, CancellationToken cancellationToken)
        {
            if (_user is null || _user.Id != id) return Task.FromResult(false);
            _user = _user with { IsBlocked = blocked };
            return Task.FromResult(true);
        }
    }
}

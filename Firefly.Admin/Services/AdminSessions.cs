using System.Net;
using Microsoft.Extensions.Caching.Memory;

namespace Firefly.Admin.Services;

public sealed class AdminSessions(TimeProvider clock) : IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 1024 });
    private sealed class Session(AdminTokens tokens, Administrator user, DateTimeOffset expires)
    {
        public AdminTokens Tokens = tokens;
        public Administrator User = user;
        public DateTimeOffset Expires = expires;
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    public string Create(AdminTokens tokens, Administrator user)
    {
        var id = Guid.NewGuid().ToString("N");
        var expires = clock.GetUtcNow().AddHours(4);
        _cache.Set(id, new Session(tokens, user, expires), new MemoryCacheEntryOptions { Size = 1, AbsoluteExpiration = expires });
        return id;
    }

    public async Task<bool> ValidateAsync(string id, string? userId, AdminApiClient api, CancellationToken cancellation)
    {
        if (!_cache.TryGetValue<Session>(id, out var session) || session == null) return false;
        await session.Gate.WaitAsync(cancellation);
        try
        {
            if (!_cache.TryGetValue<Session>(id, out var current) || current != session || session.Expires <= clock.GetUtcNow() || session.User.Id != userId) return false;
            Administrator user;
            try { user = await api.CurrentAsync(session.Tokens.Token, cancellation); }
            catch (AdminApiFailure error) when (error.Status == HttpStatusCode.Unauthorized)
            {
                session.Tokens = await api.RefreshAsync(session.Tokens.RefreshToken, cancellation);
                user = await api.CurrentAsync(session.Tokens.Token, cancellation);
            }
            if (user.Id != session.User.Id) { _cache.Remove(id); return false; }
            return true;
        }
        catch (AdminApiFailure) { _cache.Remove(id); return false; }
        finally { session.Gate.Release(); }
    }

    public async Task LogoutAsync(string? id, AdminApiClient api, CancellationToken cancellation)
    {
        if (id == null || !_cache.TryGetValue<Session>(id, out var session) || session == null) return;
        _cache.Remove(id);
        await session.Gate.WaitAsync(cancellation);
        try { await api.LogoutAsync(session.Tokens, cancellation); }
        finally { session.Gate.Release(); }
    }

    public void Dispose() => _cache.Dispose();
}

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Firefly.Admin.Services;

public sealed record AdminTokens(string Token, string RefreshToken);
public sealed record Administrator(string Id, string UserName);
public sealed class AdminApiFailure(HttpStatusCode status) : Exception("Nie udało się potwierdzić dostępu do panelu.")
{
    public HttpStatusCode Status { get; } = status;
}

public sealed class AdminApiClient(HttpClient client)
{
    public Task<AdminTokens> LoginAsync(string identifier, string password, CancellationToken cancellation)
        => ReadAsync<AdminTokens>(HttpMethod.Post, "authentication/admin-login", null, new { identifier, password }, cancellation);

    public Task<AdminTokens> RefreshAsync(string refreshToken, CancellationToken cancellation)
        => ReadAsync<AdminTokens>(HttpMethod.Post, "authentication/refresh-token", null, new { refreshToken }, cancellation);

    public Task<Administrator> CurrentAsync(string token, CancellationToken cancellation)
        => ReadAsync<Administrator>(HttpMethod.Get, "authentication/admin-session", token, null, cancellation);

    public async Task LogoutAsync(AdminTokens tokens, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "authentication/logout")
        { Content = JsonContent.Create(new { refreshToken = tokens.RefreshToken }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Token);
        try { using var response = await client.SendAsync(request, cancellation); }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
    }

    private async Task<T> ReadAsync<T>(HttpMethod method, string path, string? token, object? body, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body != null) request.Content = JsonContent.Create(body);
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await client.SendAsync(request, cancellation);
            if (response.StatusCode != HttpStatusCode.OK) throw new AdminApiFailure(response.StatusCode);
            var value = await response.Content.ReadFromJsonAsync<T>(cancellation);
            if (value is AdminTokens tokens && (string.IsNullOrWhiteSpace(tokens.Token) || string.IsNullOrWhiteSpace(tokens.RefreshToken)))
                throw new JsonException();
            if (value is Administrator user && (!Guid.TryParse(user.Id, out _) || string.IsNullOrWhiteSpace(user.UserName)))
                throw new JsonException();
            return value ?? throw new JsonException();
        }
        catch (HttpRequestException) { throw new AdminApiFailure(HttpStatusCode.ServiceUnavailable); }
        catch (JsonException) { throw new AdminApiFailure(HttpStatusCode.BadGateway); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new AdminApiFailure(HttpStatusCode.GatewayTimeout); }
    }
}

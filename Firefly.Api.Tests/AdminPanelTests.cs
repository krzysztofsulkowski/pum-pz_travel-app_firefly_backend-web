using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Firefly.Admin;
using Firefly.Admin.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Firefly.Api.Tests;

public class AdminPanelTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private readonly Dictionary<string, string> _cookies = [];
    private readonly ConcurrentQueue<string> _paths = new();
    private readonly string _userId = Guid.NewGuid().ToString();
    private int _loginStatus = 200, _sessionStatus = 200, _refreshes, _logouts;
    private bool _expired;
    private const string Access = "access-only-on-server", Refresh = "refresh-only-on-server", Password = "fixture-password";
    private static readonly Regex Csrf = new("<input(?=[^>]*name=\"__RequestVerificationToken\")[^>]*value=\"([^\"]+)\"");

    private sealed class ApiHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
    private static HttpResponseMessage Json(object value, int status = 200) => new((HttpStatusCode)status) { Content = JsonContent.Create(value) };

    public async Task InitializeAsync()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Firefly.Admin"));
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { EnvironmentName = "Development", ApplicationName = typeof(AdminApplication).Assembly.FullName, ContentRootPath = root });
        builder.Logging.ClearProviders(); builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Api:BaseUrl"] = "https://api.firefly.test/api/" });
        AdminApplication.ConfigureServices(builder);
        builder.Services.AddHttpClient<AdminApiClient>().ConfigurePrimaryHttpMessageHandler(() => new ApiHandler(async request =>
        {
            var path = request.RequestUri!.AbsolutePath; _paths.Enqueue(path);
            if (path.EndsWith("admin-login"))
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                Assert.Equal("admin", body.RootElement.GetProperty("identifier").GetString());
                Assert.Equal(Password, body.RootElement.GetProperty("password").GetString());
                return Json(new { token = Access, refreshToken = Refresh }, _loginStatus);
            }
            if (path.EndsWith("admin-session"))
            {
                Assert.NotNull(request.Headers.Authorization);
                if (_expired && request.Headers.Authorization.Parameter == Access) return Json(new { }, 401);
                return Json(new { id = _userId, userName = "Administrator testowy" }, _sessionStatus);
            }
            if (path.EndsWith("refresh-token"))
            {
                Interlocked.Increment(ref _refreshes);
                return Json(new { token = "refreshed-access-only-on-server", refreshToken = "rotated-refresh-only-on-server" });
            }
            if (path.EndsWith("logout")) { Interlocked.Increment(ref _logouts); return Json(new { }); }
            throw new InvalidOperationException("Panel must not fetch user management data.");
        }));
        _app = builder.Build(); AdminApplication.ConfigurePipeline(_app); await _app.StartAsync();
        _client = _app.GetTestClient(); _client.BaseAddress = new Uri("https://localhost");
    }
    public async Task DisposeAsync() { _client.Dispose(); await _app.DisposeAsync(); }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, Dictionary<string, string>? data = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (_cookies.Count != 0) request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        if (data != null) request.Content = new FormUrlEncodedContent(data);
        var response = await _client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            foreach (var cookie in cookies)
            {
                var parts = cookie.Split(';')[0].Split('=', 2);
                if (parts[1].Length == 0) _cookies.Remove(parts[0]); else _cookies[parts[0]] = parts[1];
            }
        return response;
    }
    private async Task<HttpResponseMessage> Login(string returnUrl = "/Users")
    {
        var page = await Send(HttpMethod.Get, "/Login");
        var token = Csrf.Match(await page.Content.ReadAsStringAsync()).Groups[1].Value;
        Assert.NotEmpty(token);
        return await Send(HttpMethod.Post, "/Login", new()
        { ["Input.Identifier"] = "admin", ["Input.Password"] = Password, ["ReturnUrl"] = returnUrl, ["__RequestVerificationToken"] = token });
    }

    [Fact]
    public async Task AnonymousPagesChallengeAndLoginIsCsrfProtectedWithoutCallingApi()
    {
        foreach (var path in new[] { "/", "/Users", "/Logout" })
        {
            var response = await Send(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode); Assert.Contains("/Login", response.Headers.Location!.ToString());
        }
        var post = await Send(HttpMethod.Post, "/Login", new() { ["Input.Identifier"] = "admin", ["Input.Password"] = Password });
        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode); Assert.Empty(_paths);
        var login = await Send(HttpMethod.Get, "/Login");
        Assert.True(login.Headers.CacheControl!.NoStore);
        Assert.Contains("frame-ancestors 'none'", login.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task LoginCallsExistingEndpointAndCookieNeverContainsTokensOrPassword()
    {
        var login = await Login("https://outside.example/");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode); Assert.Equal("/Users", login.Headers.Location!.ToString());
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-Firefly.Admin="));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase); Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        foreach (var secret in new[] { Access, Refresh, Password }) Assert.DoesNotContain(secret, cookie);
        var page = await Send(HttpMethod.Get, "/Users"); Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Ten moduł będzie wkrótce dostępny.", html); Assert.Contains("Administrator testowy", html);
        foreach (var secret in new[] { Access, Refresh, Password }) Assert.DoesNotContain(secret, html);
        Assert.Contains("/api/authentication/admin-login", _paths);
        Assert.All(_paths, path => Assert.StartsWith("/api/authentication/", path));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(500)]
    public async Task FailedLoginShowsErrorWithoutCreatingSessionOrEchoingPassword(int status)
    {
        _loginStatus = status;
        var response = await Login(); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(); Assert.Contains("validation-summary-errors", html);
        Assert.DoesNotContain(Password, html); Assert.DoesNotContain(Access, html);
        Assert.DoesNotContain(_cookies.Keys, key => key == "__Host-Firefly.Admin");
    }

    [Fact]
    public async Task NonAdminTokenReturnedByLoginStillCannotCreatePanelSession()
    {
        _sessionStatus = 403;
        var response = await Login(); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(_cookies.Keys, key => key == "__Host-Firefly.Admin"); Assert.Equal(1, _logouts);
        Assert.Equal(HttpStatusCode.Redirect, (await Send(HttpMethod.Get, "/Users")).StatusCode);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(500)]
    public async Task LostPermissionsOrUnavailableApiFailClosedAndRemoveCookie(int status)
    {
        await Login(); _sessionStatus = status;
        var response = await Send(HttpMethod.Get, "/Users"); Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.DoesNotContain(_cookies.Keys, key => key == "__Host-Firefly.Admin");
        Assert.DoesNotContain("Administrator testowy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ExpiredAccessIsRefreshedOnceForConcurrentPageRequests()
    {
        await Login(); _expired = true;
        var cookie = string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}"));
        async Task<HttpResponseMessage> Read()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/Users"); request.Headers.Add("Cookie", cookie);
            return await _client.SendAsync(request);
        }
        var responses = await Task.WhenAll(Read(), Read());
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(1, _refreshes);
    }

    [Fact]
    public async Task LogoutRequiresCsrfAndPostAndOldCookieCannotBeReplayed()
    {
        await Login();
        var oldCookie = _cookies["__Host-Firefly.Admin"];
        var page = await Send(HttpMethod.Get, "/Logout"); Assert.Equal(HttpStatusCode.OK, page.StatusCode); Assert.Equal(0, _logouts);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/Logout", new())).StatusCode);
        var token = Csrf.Match(await page.Content.ReadAsStringAsync()).Groups[1].Value;
        Assert.Equal(HttpStatusCode.Redirect, (await Send(HttpMethod.Post, "/Logout", new() { ["__RequestVerificationToken"] = token })).StatusCode);
        Assert.Equal(1, _logouts);
        _cookies["__Host-Firefly.Admin"] = oldCookie;
        Assert.Equal(HttpStatusCode.Redirect, (await Send(HttpMethod.Get, "/Users")).StatusCode);
    }

    [Fact]
    public async Task MalformedCookieAndRestartedServerStateCannotAuthorize()
    {
        _cookies["__Host-Firefly.Admin"] = "not-a-cookie";
        Assert.Equal(HttpStatusCode.Redirect, (await Send(HttpMethod.Get, "/Users")).StatusCode);
        await Login();
        _client.Dispose(); await _app.DisposeAsync();
        await InitializeAsync();
        Assert.Equal(HttpStatusCode.Redirect, (await Send(HttpMethod.Get, "/Users")).StatusCode);
    }
}

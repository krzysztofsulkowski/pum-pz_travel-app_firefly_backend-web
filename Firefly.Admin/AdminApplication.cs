using System.Security.Claims;
using Firefly.Admin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Firefly.Admin;

public static class AdminApplication
{
    public const string Scheme = "FireflyAdmin";
    public const string SessionClaim = "firefly.admin.session";

    public static void ConfigureServices(WebApplicationBuilder builder)
    {
        var address = builder.Configuration["Api:BaseUrl"] ?? "https://localhost:7106/api/";
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 || !uri.AbsolutePath.EndsWith("/api/", StringComparison.Ordinal) ||
            (uri.Scheme != "https" && !(builder.Environment.IsDevelopment() && uri.Scheme == "http" && uri.IsLoopback)))
            throw new InvalidOperationException("Api:BaseUrl musi wskazywać zaufany adres HTTPS kończący się /api/ (HTTP tylko lokalnie w Development).");
        builder.Services.AddHttpClient<AdminApiClient>(client =>
        {
            client.BaseAddress = uri;
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<AdminSessions>();
        builder.Services.AddAuthentication(Scheme).AddCookie(Scheme, options =>
        {
            options.Cookie.Name = "__Host-Firefly.Admin";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
            options.LoginPath = "/Login";
            options.AccessDeniedPath = "/Login";
            options.ExpireTimeSpan = TimeSpan.FromHours(4);
            options.SlidingExpiration = false;
            options.Events.OnValidatePrincipal = async context =>
            {
                var sessions = context.HttpContext.RequestServices.GetRequiredService<AdminSessions>();
                var client = context.HttpContext.RequestServices.GetRequiredService<AdminApiClient>();
                var id = context.Principal?.FindFirstValue(SessionClaim);
                var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (id == null || !await sessions.ValidateAsync(id, userId, client, context.HttpContext.RequestAborted))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(Scheme);
                }
            };
        });
        builder.Services.AddAuthorization(options => options.FallbackPolicy =
            new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder(Scheme).RequireAuthenticatedUser().RequireRole("Administrator").Build());
        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "__Host-Firefly.Admin.Csrf";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        builder.Services.AddRazorPages();
    }

    public static void ConfigurePipeline(WebApplication app)
    {
        if (!app.Environment.IsDevelopment()) app.UseHsts();
        app.UseExceptionHandler("/Error");
        app.UseHttpsRedirection();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self'; font-src 'self'; img-src 'self'; script-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.XFrameOptions = "DENY";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers.CacheControl = "no-store";
            await next();
        });
        app.UseStaticFiles();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapRazorPages();
    }
}

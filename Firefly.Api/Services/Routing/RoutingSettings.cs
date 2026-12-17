namespace Firefly.Api.Services.Routing;

public class RoutingSettings
{
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 10;
    public int CacheMinutes { get; set; } = 60;
}

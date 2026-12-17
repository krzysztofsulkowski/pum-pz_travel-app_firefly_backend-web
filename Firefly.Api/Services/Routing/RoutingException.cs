using System.Net;
using Firefly.Api.Services.Errors;

namespace Firefly.Api.Services.Routing;

public sealed class RoutingException(string code, string message, HttpStatusCode statusCode) : Exception(message)
{
    public ServiceError Error { get; } = new(code, message);
    public HttpStatusCode StatusCode { get; } = statusCode;
}

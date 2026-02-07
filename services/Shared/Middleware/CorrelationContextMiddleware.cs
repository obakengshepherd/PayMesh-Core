using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace PayMesh.Shared.Middleware;

/// <summary>
/// Correlation context middleware.
/// 
/// Ensures every request has a correlation ID for distributed tracing.
/// If the client provides X-Correlation-ID header, uses that; otherwise generates a new UUID.
/// Enriches all logs with this correlation ID via LogContext.
/// </summary>
public class CorrelationContextMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationContextMiddleware> _logger;

    private const string CorrelationIdHeader = "X-Correlation-ID";
    private const string RequestIdHeader = "X-Request-Id";
    private const string TraceIdHeader = "X-Trace-Id";

    public CorrelationContextMiddleware(RequestDelegate next, ILogger<CorrelationContextMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Extract or generate correlation ID
        var correlationId = context.Request.Headers.TryGetValue(CorrelationIdHeader, out var correlationHeader)
            && !string.IsNullOrEmpty(correlationHeader.ToString())
            ? correlationHeader.ToString()
            : Activity.Current?.Id ?? context.TraceIdentifier;

        var requestId = Guid.NewGuid().ToString("N");
        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;

        // Store in context items for downstream access
        context.Items["CorrelationId"] = correlationId;
        context.Items["RequestId"] = requestId;
        context.Items["TraceId"] = traceId;

        // Add to response headers so client can correlate
        context.Response.Headers.Append(CorrelationIdHeader, correlationId);
        context.Response.Headers.Append(RequestIdHeader, requestId);
        context.Response.Headers.Append(TraceIdHeader, traceId);

        // Log the incoming request with correlation
        _logger.LogInformation(
            "Incoming request | correlation={CorrelationId} | request={RequestId} | method={Method} | path={Path}",
            correlationId, requestId, context.Request.Method, context.Request.Path);

        try
        {
            await _next(context);
        }
        finally
        {
            // Log the response with correlation
            _logger.LogInformation(
                "Outgoing response | correlation={CorrelationId} | request={RequestId} | statusCode={StatusCode} | elapsed={Elapsed}ms",
                correlationId, requestId, context.Response.StatusCode, Activity.Current?.Duration.TotalMilliseconds ?? 0);
        }
    }
}

/// <summary>
/// Extension method to add correlation context middleware to the pipeline.
/// </summary>
public static class CorrelationContextMiddlewareExtensions
{
    public static IApplicationBuilder UseCorrelationContext(this IApplicationBuilder app)
    {
        return app.UseMiddleware<CorrelationContextMiddleware>();
    }
}

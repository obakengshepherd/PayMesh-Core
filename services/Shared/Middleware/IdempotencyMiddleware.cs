using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace PayMesh.Shared.Middleware;

/// <summary>
/// Idempotency middleware.
///
/// How it works:
///   1. Client sends header  X-Idempotency-Key: <uuid>
///   2. On first request:  process normally, cache (key → response body) with TTL = 24 h
///   3. On replay:         return cached body with 200 and header X-Idempotent-Replayed: true
///
/// Why it matters:
///   - Network retries must NEVER create duplicate payments.
///   - PCI-DSS and SA banking regs require this.
/// </summary>
public class IdempotencyMiddleware
{
    private const string IdempotencyHeader  = "X-Idempotency-Key";
    private const string ReplayedHeader     = "X-Idempotent-Replayed";
    private static readonly TimeSpan        CacheTtl = TimeSpan.FromHours(24);

    private readonly RequestDelegate        _next;
    private readonly IDistributedCache      _cache;
    private readonly ILogger<IdempotencyMiddleware> _logger;

    public IdempotencyMiddleware(
        RequestDelegate next,
        IDistributedCache cache,
        ILogger<IdempotencyMiddleware> logger)
    {
        _next   = next;
        _cache  = cache;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Only intercept POST / PUT — GET is naturally idempotent
        if (context.Request.Method is not "POST" and not "PUT")
        {
            await _next(context);
            return;
        }

        var idempotencyKey = context.Request.Headers.GetCommaSeparatedValues(IdempotencyHeader)
                                    .FirstOrDefault();

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            // No key supplied — pass through (gateway can enforce requirement)
            await _next(context);
            return;
        }

        // ── Validate format (must be valid GUID)
        if (!Guid.TryParse(idempotencyKey, out var parsedKey))
        {
            context.Response.StatusCode = 400;
            await context.Response.WriteAsync(
                JsonSerializer.Serialize(new { error = "X-Idempotency-Key must be a valid UUID." }));
            return;
        }

        var cacheKey = $"idempotency:{parsedKey}";

        // ── Cache HIT → replay
        var cached = await _cache.GetStringAsync(cacheKey);
        if (cached is not null)
        {
            _logger.LogInformation(
                "Idempotent replay for key {Key} on {Path}",
                parsedKey, context.Request.Path);

            context.Response.Headers.Append(ReplayedHeader, "true");
            context.Response.ContentType = "application/json";
            context.Response.StatusCode  = 200;
            await context.Response.WriteAsync(cached);
            return;
        }

        // ── Cache MISS → capture response body, then store
        var originalBody = context.Response.Body;
        using var capture = new MemoryStream();
        context.Response.Body = capture;

        await _next(context);                          // downstream handler runs

        capture.Position = 0;
        var responseBody = await new StreamReader(capture).ReadToEndAsync();

        // Write back to the real response stream
        context.Response.Body = originalBody;
        await context.Response.WriteAsync(responseBody);

        // Only cache successful mutations (2xx)
        if (context.Response.StatusCode >= 200 && context.Response.StatusCode < 300)
        {
            await _cache.SetStringAsync(cacheKey, responseBody, new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = CacheTtl
            });

            _logger.LogInformation(
                "Idempotency key {Key} cached for {Ttl}",
                parsedKey, CacheTtl);
        }
    }
}

// ── Extension to wire it into the pipeline cleanly
public static class IdempotencyMiddlewareExtensions
{
    public static IApplicationBuilder UseIdempotency(this IApplicationBuilder app) =>
        app.UseMiddleware<IdempotencyMiddleware>();
}

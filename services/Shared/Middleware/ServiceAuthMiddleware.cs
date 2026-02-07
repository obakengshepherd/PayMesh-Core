using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace PayMesh.Shared.Middleware;

/// <summary>
/// Configuration block — bind from appsettings.json → Environment.
/// In production this rotates via a secrets manager (Vault / AWS SM).
/// </summary>
public class ServiceAuthOptions
{
    /// <summary>Symmetric key used to sign inter-service JWTs. Min 32 bytes.</summary>
    public string SigningKey   { get; set; } = string.Empty;
    /// <summary>Issuer claim expected in every inbound token.</summary>
    public string Issuer       { get; set; } = "paymesh-internal";
    /// <summary>Audience claim expected (= the *receiving* service name).</summary>
    public string Audience     { get; set; } = string.Empty;
    /// <summary>Whitelist of service names whose tokens we trust.</summary>
    public List<string> TrustedServices { get; set; } = new();
}

/// <summary>
/// Lightweight M2M auth middleware.
///
/// Flow:
///   1. Extract Bearer token from Authorization header.
///   2. Verify HMAC-SHA256 signature with shared symmetric key.
///   3. Validate iss (issuer) is in TrustedServices whitelist.
///   4. Validate aud (audience) matches THIS service.
///   5. Validate exp (not expired).
///   6. Populate HttpContext.User with claims so downstream code
///      can do role / permission checks the normal ASP.NET way.
///
/// Why not OAuth2 client_credentials?
///   For a demo / MVP the shared-secret approach keeps infra lean.
///   Swap to proper client_credentials by replacing Verify() with
///   a call to your IdP's /introspect endpoint.
/// </summary>
public class ServiceAuthMiddleware
{
    private readonly RequestDelegate          _next;
    private readonly ServiceAuthOptions       _options;
    private readonly ILogger<ServiceAuthMiddleware> _logger;

    public ServiceAuthMiddleware(
        RequestDelegate next,
        IOptions<ServiceAuthOptions> options,
        ILogger<ServiceAuthMiddleware> logger)
    {
        _next    = next;
        _options = options.Value;
        _logger  = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // ── Skip health-check endpoints — probes must not need a token
        if (context.Request.Path.StartsWithSegments("/health") ||
            context.Request.Path.StartsWithSegments("/ready") ||
            context.Request.Path.StartsWithSegments("/live"))
        {
            await _next(context);
            return;
        }

        var authHeader = context.Request.Headers.Authorization;
        var authHeaderStr = authHeader.ToString();
        if (string.IsNullOrEmpty(authHeaderStr) || !authHeaderStr.StartsWith("Bearer "))
        {
            _logger.LogWarning("Missing or malformed Authorization header from {IP}",
                context.Connection.RemoteIpAddress);
            context.Response.StatusCode = 401;
            await context.Response.WriteAsync(
                JsonSerializer.Serialize(new { error = "Missing Bearer token." }));
            return;
        }

        var token = authHeaderStr.Substring(7);   // strip "Bearer "

        try
        {
            var claims = ValidateToken(token);
            // ── Attach an authenticated identity so controllers see context.User
            context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "ServiceAuth"));

            _logger.LogDebug(
                "Service {Svc} authenticated successfully",
                claims.FirstOrDefault(c => c.Type == ClaimTypes.Name)?.Value);

            await _next(context);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Token validation failed: {Msg}", ex.Message);
            context.Response.StatusCode = 401;
            await context.Response.WriteAsync(
                JsonSerializer.Serialize(new { error = "Invalid or expired token." }));
        }
    }

    // ─────────────────────────────────────────────────────
    // A real production system uses Microsoft.IdentityModel
    // for full JWT validation. This is a *self-contained*
    // implementation so the project has zero extra IdP deps
    // and you can see exactly what's happening.
    // ─────────────────────────────────────────────────────
    private List<Claim> ValidateToken(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) throw new Exception("Token must have 3 segments.");

        var header  = Decode(parts[0]);
        var payload = Decode(parts[1]);
        var sig     = parts[2];

        // ── Verify HMAC-SHA256 signature
        using var hmac = new System.Security.Cryptography.HMACSHA256(
            Encoding.UTF8.GetBytes(_options.SigningKey));
        var expectedSig = Convert.ToBase64String(
            hmac.ComputeHash(Encoding.UTF8.GetBytes($"{parts[0]}.{parts[1]}")))
            .Replace("+", "-").Replace("/", "_").TrimEnd('=');   // base64url

        if (sig != expectedSig)
            throw new Exception("Signature mismatch.");

        // ── Parse payload
        var claims = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(payload)
                     ?? throw new Exception("Empty payload.");

        // ── exp check
        if (claims.TryGetValue("exp", out var expEl))
        {
            var exp = DateTimeOffset.FromUnixTimeSeconds(expEl.GetInt64());
            if (DateTimeOffset.UtcNow > exp)
                throw new Exception("Token expired.");
        }

        // ── iss check (must be in trusted list)
        var iss = claims.TryGetValue("iss", out var issEl) ? issEl.GetString() ?? "" : "";
        if (!_options.TrustedServices.Contains(iss))
            throw new Exception($"Untrusted issuer: {iss}");

        // ── aud check
        var aud = claims.TryGetValue("aud", out var audEl) ? audEl.GetString() ?? "" : "";
        if (aud != _options.Audience)
            throw new Exception($"Audience mismatch. Expected {_options.Audience}, got {aud}.");

        // ── Convert to .NET Claims
        var dotnetClaims = new List<Claim>();
        if (claims.TryGetValue("sub", out var sub))
            dotnetClaims.Add(new Claim(ClaimTypes.Name, sub.GetString()!));
        if (claims.TryGetValue("svc_id", out var svcId))
            dotnetClaims.Add(new Claim("svc_id", svcId.GetString()!));
        dotnetClaims.Add(new Claim("iss", iss));
        dotnetClaims.Add(new Claim("aud", aud));

        return dotnetClaims;
    }

    private static string Decode(string segment)
    {
        // base64url → base64
        segment = segment.Replace("-", "+").Replace("_", "/");
        switch (segment.Length % 4)
        {
            case 2: segment += "=="; break;
            case 3: segment += "=";  break;
        }
        return Encoding.UTF8.GetString(Convert.FromBase64String(segment));
    }
}

// ── Token generator utility — used by each service when it calls another
public static class ServiceTokenHelper
{
    /// <summary>
    /// Mint a machine-identity token.
    /// <paramref name="serviceName"> = the CALLER (becomes sub + iss).
    /// <paramref name="targetAudience"> = the CALLEE (becomes aud).
    /// </summary>
    public static string GenerateToken(string serviceName, string targetAudience, string signingKey, TimeSpan? lifetime = null)
    {
        lifetime ??= TimeSpan.FromMinutes(15);

        var header  = Base64UrlEncode(JsonSerializer.Serialize(new { alg = "HS256", typ = "JWT" }));
        var payload = Base64UrlEncode(JsonSerializer.Serialize(new
        {
            sub    = serviceName,
            iss    = serviceName,
            aud    = targetAudience,
            iat    = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            exp    = DateTimeOffset.UtcNow.Add(lifetime.Value).ToUnixTimeSeconds(),
            svc_id = Guid.NewGuid().ToString()
        }));

        using var hmac = new System.Security.Cryptography.HMACSHA256(
            Encoding.UTF8.GetBytes(signingKey));
        var sig = Base64UrlEncode(
            Encoding.UTF8.GetString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{header}.{payload}"))));

        return $"{header}.{payload}.{sig}";
    }

    private static string Base64UrlEncode(string input) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(input))
               .Replace("+", "-").Replace("/", "_").TrimEnd('=');

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
               .Replace("+", "-").Replace("/", "_").TrimEnd('=');
}

public static class ServiceAuthExtensions
{
    public static IApplicationBuilder UseServiceAuth(this IApplicationBuilder app) =>
        app.UseMiddleware<ServiceAuthMiddleware>();
}

using PayMesh.Payments.Controllers;
using PayMesh.Payments.Data;
using PayMesh.Payments.Services;
using PayMesh.Shared.Messaging;
using PayMesh.Shared.Middleware;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Serilog;

// ─── Bootstrap ───────────────────────────────────────────────────────────────
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console(outputTemplate:
        "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext,-40} {Message:lj}{NewLine}{Exception}")
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Service", "PayMesh.Payments")
    .CreateLogger();

var builder = WebApplication.CreateBuilder(args);

// ─── Configuration ───────────────────────────────────────────────────────────
builder.Configuration
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true)
    .AddEnvironmentVariables(prefix: "PAYMESH_");   // env overrides (k8s ConfigMaps)

// ─── Logging ─────────────────────────────────────────────────────────────────
builder.Services.AddSerilog();

// ─── EF Core / PostgreSQL ────────────────────────────────────────────────────
builder.Services.AddDbContext<PaymentsDbContext>(options =>
{
    var connStr = builder.Configuration.GetConnectionString("PaymentsDb")
                  ?? throw new InvalidOperationException("ConnectionStrings:PaymentsDb is required.");
    options.UseNpgsql(connStr);
});

// ─── Caching (Redis for idempotency middleware) ──────────────────────────────
var redisUrl = builder.Configuration["Redis:Url"] ?? "localhost:6379";
builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redisUrl);

// ─── RabbitMQ publisher ──────────────────────────────────────────────────────
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection("RabbitMq"));
builder.Services.AddSingleton<EventPublisher>(sp =>
{
    var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<RabbitMqOptions>>().Value;
    return new EventPublisher(opts);
});

// ─── Service-to-service auth options ─────────────────────────────────────────
builder.Services.Configure<ServiceAuthOptions>(builder.Configuration.GetSection("ServiceAuth"));

// ─── Business logic ──────────────────────────────────────────────────────────
builder.Services.AddScoped<PaymentService>();
builder.Services.AddSingleton<PaymentEventConsumer>(sp =>
{
    var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<RabbitMqOptions>>().Value;
    var db = sp.GetRequiredService<PaymentsDbContext>();
    return new PaymentEventConsumer(opts, db);
});

// ─── Web layer ────────────────────────────────────────────────────────────────
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title   = "PayMesh – Payments Service",
        Version = "v1",
        Description = "Handles payment authorization, idempotent retries, and event publishing."
    });
});

// ─── Health checks ───────────────────────────────────────────────────────────
builder.Services.AddHealthChecks();

// ─── Build ───────────────────────────────────────────────────────────────────
var app = builder.Build();

// ─── Middleware pipeline (ORDER MATTERS) ─────────────────────────────────────
app.UseSerilogRequestLogging();              // 1. log every request
app.UseCorrelationContext();                 // 2. correlation ID propagation
app.UseServiceAuth();                        // 3. validate M2M token
app.UseIdempotency();                        // 4. idempotency check/cache
app.UseSwagger();                            // 5. Swagger JSON
app.UseSwaggerUI();                          // 6. Swagger UI
app.UseRouting();                            // 7. route matching
app.UseAuthorization();
app.MapControllers();                        // 8. controllers
app.MapHealthChecks("/health");             // 9. /health → Kubernetes liveness

// ─── Auto-migrate on startup (dev convenience; use separate migration job in prod)
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
    await db.Database.MigrateAsync();
    Log.Information("PaymentsDb migration complete.");
}

Log.Information("PayMesh.Payments starting on port {Port}", builder.Configuration["Kestrel:Endpoints:Http:Url"] ?? "8080");
await app.RunAsync();

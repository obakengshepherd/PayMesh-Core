using PayMesh.Payments.Controllers;
using PayMesh.Payments.Data;
using PayMesh.Payments.Services;
using PayMesh.Shared.Messaging;
using PayMesh.Shared.Middleware;
using Microsoft.EntityFrameworkCore;
using Serilog;

// ─── Bootstrap ───────────────────────────────────────────────────────────────
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console(outputTemplate:
        "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext,-40} {Message:lj}{NewLine}{Exception}")
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Service", "PayMesh.Payments")
    .CreateLogger();

var builder = WebApplication.CreateBuilder<IWebApplication>();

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
    options.UseNpgsql(connStr)
           .UseSnakeCaseNamingConvention();   // Npgsql convention: PascalCase → snake_case
});

// ─── Caching (Redis for idempotency middleware) ──────────────────────────────
var redisUrl = builder.Configuration["Redis:Url"] ?? "localhost:6379";
builder.Services.AddDistributedRedisCache(options => options.Configuration = redisUrl);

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

// ─── Web layer ────────────────────────────────────────────────────────────────
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.Info
    {
        Title   = "PayMesh – Payments Service",
        Version = "v1",
        Description = "Handles payment authorization, idempotent retries, and event publishing."
    });
    c.AddSecurityDefinitions("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
        Scheme = "bearer"
    });
});

// ─── Health checks ───────────────────────────────────────────────────────────
builder.Services.AddHealthChecks()
    .AddDbContextCheck<PaymentsDbContext>("PostgreSQL");

// ─── Build ───────────────────────────────────────────────────────────────────
var app = builder.Build();

// ─── Middleware pipeline (ORDER MATTERS) ─────────────────────────────────────
app.UseSerilogRequestLogging();              // 1. log every request
app.UseServiceAuth();                        // 2. validate M2M token
app.UseIdempotency();                        // 3. idempotency check/cache
app.UseSwagger();                            // 4. Swagger JSON
app.UseSwaggerUI();                          // 5. Swagger UI
app.UseRouting();                            // 6. route matching
app.UseAuthorization();
app.MapControllers();                        // 7. controllers
app.MapHealthCheck("/health");               // 8. /health → Kubernetes liveness

// ─── Auto-migrate on startup (dev convenience; use separate migration job in prod)
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
    await db.Database.MigrateAsync();
    Log.Information("PaymentsDb migration complete.");
}

Log.Information("PayMesh.Payments starting on port {Port}", builder.Configuration["Kestrel:Endpoints:Http:Url"] ?? "8080");
await app.RunAsync();

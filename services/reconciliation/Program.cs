using PayMesh.Reconciliation.Data;
using PayMesh.Reconciliation.Services;
using PayMesh.Shared.Messaging;
using PayMesh.Shared.Middleware;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext,-40} {Message:lj}{NewLine}{Exception}")
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Service", "PayMesh.Reconciliation")
    .CreateLogger();

var builder = WebApplication.CreateBuilder(args);

builder.Configuration
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddEnvironmentVariables(prefix: "PAYMESH_");

builder.Services.AddSerilog();

builder.Services.AddDbContext<ReconciliationDbContext>(options =>
{
    var connStr = builder.Configuration.GetConnectionString("ReconciliationDb")
                  ?? throw new InvalidOperationException("ConnectionStrings:ReconciliationDb is required.");
    options.UseNpgsql(connStr);
});

var redisUrl = builder.Configuration["Redis:Url"] ?? "localhost:6379";
builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redisUrl);

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection("RabbitMq"));
builder.Services.AddSingleton<EventPublisher>(sp =>
{
    var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<RabbitMqOptions>>().Value;
    return new EventPublisher(opts);
});

builder.Services.Configure<ServiceAuthOptions>(builder.Configuration.GetSection("ServiceAuth"));
builder.Services.AddScoped<ReconciliationService>();
builder.Services.AddSingleton<ReconciliationEventConsumer>(sp =>
{
    var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<RabbitMqOptions>>().Value;
    var db = sp.GetRequiredService<ReconciliationDbContext>();
    return new ReconciliationEventConsumer(opts, db);
});
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "PayMesh – Reconciliation Service", Version = "v1",
        Description = "Two-way matching engine: internal ledger vs bank statement. Detects MISSING, AMOUNT_MISMATCH, STATUS_MISMATCH, and DUPLICATE records."
    });
});

builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseCorrelationContext();
app.UseServiceAuth();
app.UseIdempotency();
app.UseSwagger();
app.UseSwaggerUI();
app.UseRouting();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ReconciliationDbContext>();
    await db.Database.MigrateAsync();
    Log.Information("ReconciliationDb migration complete.");
}

Log.Information("PayMesh.Reconciliation starting.");
await app.RunAsync();

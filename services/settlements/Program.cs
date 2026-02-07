using PayMesh.Settlements.Data;
using PayMesh.Settlements.Services;
using PayMesh.Shared.Messaging;
using PayMesh.Shared.Middleware;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext,-40} {Message:lj}{NewLine}{Exception}")
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Service", "PayMesh.Settlements")
    .CreateLogger();

var builder = WebApplication.CreateBuilder(args);

builder.Configuration
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddEnvironmentVariables(prefix: "PAYMESH_");

builder.Services.AddSerilog();

builder.Services.AddDbContext<SettlementsDbContext>(options =>
{
    var connStr = builder.Configuration.GetConnectionString("SettlementsDb")
                  ?? throw new InvalidOperationException("ConnectionStrings:SettlementsDb is required.");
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
builder.Services.AddScoped<SettlementService>();
builder.Services.AddSingleton<SettlementEventConsumer>(sp =>
{
    var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<RabbitMqOptions>>().Value;
    var db = sp.GetRequiredService<SettlementsDbContext>();
    var service = sp.GetRequiredService<SettlementService>();
    return new SettlementEventConsumer(opts, db, service);
});
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "PayMesh – Settlements Service", Version = "v1",
        Description = "Batch settlement processing with fee calculation and bank submission."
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
    var db = scope.ServiceProvider.GetRequiredService<SettlementsDbContext>();
    await db.Database.MigrateAsync();
    Log.Information("SettlementsDb migration complete.");
}

Log.Information("PayMesh.Settlements starting.");
await app.RunAsync();

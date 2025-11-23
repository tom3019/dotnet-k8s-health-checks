using HealthCheckSample.Infrastructures.Extensions;
using HealthCheckSample.Infrastructures.HealthChecks;
using HealthCheckSample.Options;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddRedisCache();
builder.Services.AddKafka();

builder.Services.AddOptions<DatabaseConnectionStringOptions>().Configure(o => o.SampleDb =
    builder.Configuration.GetConnectionString("SampleDb") ?? throw new ArgumentNullException("appstettings.json",
        "Connection string 'SampleDb' not found."));


builder.Services.AddHealthChecks()
    .AddCheck("Liveness", () => HealthCheckResult.Healthy("The application is running."),
        tags: new[] { "liveness" })
    .AddCheck<StartupHealthCheck>("startup", tags: new[] { "startup" })
    .AddCheck<ReadinessHealthCheck>("readiness", tags: new[] { "readiness" });

var app = builder.Build();
app.MapOpenApi();
app.MapHealthChecks("/probe/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("liveness")
});
app.MapHealthChecks("/probe/startup", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("startup")
});
app.MapHealthChecks("/probe/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("readiness")
});

app.Lifetime.ApplicationStopping.Register(() =>
{
    Console.WriteLine(
        $"[{DateTime.UtcNow:O}] [Lifecycle] SIGTERM signal received. Initiating graceful shutdown sequence. Setting Readiness probe status to 'Unhealthy'.");

    // 將 Readiness 設為拒絕狀態
    ReadinessHealthCheck.IsShutdownInitiated = true;

    // Phase 2: Draining Delay
    // "Propagation" 指的是 K8s Endpoints 更新擴散到所有 Node 和 Load Balancer 的過程
    Console.WriteLine(
        $"[{DateTime.UtcNow:O}] [Lifecycle] Pausing for 10 seconds to allow load balancer propagation and connection draining...");

    // 等待 K8s 更新網路規則
    Thread.Sleep(TimeSpan.FromSeconds(10));

    // Phase 3: Termination
    Console.WriteLine(
        $"[{DateTime.UtcNow:O}] [Lifecycle] Drain period completed. Proceeding with resource cleanup and application termination.");
});
app.Run();
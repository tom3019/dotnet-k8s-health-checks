using Confluent.Kafka;
using HealthCheckSample.Options;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace HealthCheckSample.Infrastructures.HealthChecks;

public class ReadinessHealthCheck(
    ILogger<ReadinessHealthCheck> logger,
    IServiceProvider serviceProvider)
    : IHealthCheck
{
    public static volatile bool IsShutdownInitiated = false;
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = new())
    {
        if (IsShutdownInitiated)
        {
            return new HealthCheckResult(HealthStatus.Unhealthy, "App is stopping");
        }
        
        logger.LogInformation("Readiness: checking database connection...");
        await DatabaseConnectionCheckAsync(cancellationToken);

        logger.LogInformation("Readiness: checking Redis connection...");
        RedisConnectionCheck();

        logger.LogInformation("Readiness: checking Kafka connection...");
        KafkaConnectionCheck();
        return HealthCheckResult.Healthy("Ready: dependencies are reachable.");
    }

    /// <summary>
    /// Database connection check
    /// </summary>
    /// <param name="cancellationToken"></param>
    /// <exception cref="ArgumentNullException"></exception>
    private async Task DatabaseConnectionCheckAsync(CancellationToken cancellationToken)
    {
        var options = serviceProvider.GetRequiredService<IOptions<DatabaseConnectionStringOptions>>();
        if (string.IsNullOrEmpty(options.Value.SampleDb))
        {
            throw new ArgumentNullException(nameof(options.Value.SampleDb),
                "SampleDb connection string is not configured.");
        }

        await using var connection = new SqlConnection(options.Value.SampleDb);
        await connection.OpenAsync(cancellationToken);
    }

    /// <summary>
    /// Redis connection check
    /// </summary>
    /// <exception cref="Exception"></exception>
    private void RedisConnectionCheck()
    {
        var redis = serviceProvider.GetRequiredService<IConnectionMultiplexer>();
        if (!redis.IsConnected)
        {
            throw new Exception("Redis is not connected.");
        }
    }

    /// <summary>
    /// Kafka connection check
    /// </summary>
    /// <exception cref="Exception"></exception>
    private void KafkaConnectionCheck()
    {
        var producer = serviceProvider.GetService<IProducer<Null, string>>();
        if (producer == null)
        {
            throw new Exception("Kafka Producer is not available.");
        }

        if (producer.Handle == null || producer.Handle.IsInvalid)
        {
            throw new Exception("Kafka Producer handle is invalid.");
        }
    }
}
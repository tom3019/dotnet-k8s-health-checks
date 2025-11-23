using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Dapper;
using HealthCheckSample.Options;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace HealthCheckSample.Infrastructures.HealthChecks;

public class StartupHealthCheck(
    ILogger<StartupHealthCheck> logger,
    IServiceProvider serviceProvider)
    : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = new())
    {
        logger.LogInformation("Starting database connection check");
        await DatabaseConnectionCheckAsync(cancellationToken);

        logger.LogInformation("Starting Redis connection check");
        await RedisConnectionCheckAsync(cancellationToken);

        logger.LogInformation("Starting Kafka connection check");
        await KafkaConnectionCheckAsync(cancellationToken);
        return HealthCheckResult.Healthy("All dependencies initialized.");
    }

    /// <summary>
    /// Database connection check
    /// </summary>
    /// <param name="cancellationToken"></param>
    /// <exception cref="Exception"></exception>
    private async Task DatabaseConnectionCheckAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("SampleDb connection checking ...");
        var options = serviceProvider.GetRequiredService<IOptions<DatabaseConnectionStringOptions>>();
        if (string.IsNullOrEmpty(options.Value.SampleDb))
        {
            throw new ArgumentNullException(nameof(options.Value.SampleDb),
                "SampleDb connection string is not configured.");
        }

        await using var connection = new SqlConnection(options.Value.SampleDb);
        await connection.OpenAsync(cancellationToken);
        await connection.ExecuteAsync("SELECT 1");
        logger.LogInformation("SampleDb connection check completed successfully");
    }

    /// <summary>
    /// Redis connection check
    /// </summary>
    /// <param name="cancellationToken"></param>
    private async Task RedisConnectionCheckAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Redis connection checking ...");
        var redis = serviceProvider.GetRequiredService<IConnectionMultiplexer>();
        if (!redis.IsConnected)
        {
            throw new Exception("Redis is not connected.");
        }

        await redis.GetDatabase().PingAsync();
        logger.LogInformation("Redis connection check completed successfully");
    }

    /// <summary>
    /// Kafka connection check
    /// </summary>
    /// <param name="cancellationToken"></param>
    private async Task KafkaConnectionCheckAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Kafka connection checking ...");
        var options = serviceProvider.GetRequiredService<IOptions<KafkaConfigurationOptions>>();

        logger.LogInformation("Kafka Topic checking ...");
        
        var adminConfig = new AdminClientConfig
        {
            BootstrapServers = options.Value.BootstrapServers
        };
        using var adminClient = new AdminClientBuilder(adminConfig).Build();
        var metadata = adminClient.GetMetadata(TimeSpan.FromSeconds(10));
        var isExistTopic = metadata.Topics.Any(t => t.Topic == options.Value.Topic);
        if (!isExistTopic)
        {
            throw new Exception($"Kafka Topic '{options.Value.Topic}' is not exist.");
        }

        logger.LogInformation("Topic {Topic} is exist ...", options.Value.Topic);
        logger.LogInformation("Kafka connection check completed successfully");
    }
}
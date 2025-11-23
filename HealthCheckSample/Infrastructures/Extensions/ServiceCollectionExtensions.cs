using Confluent.Kafka;
using HealthCheckSample.Options;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace HealthCheckSample.Infrastructures.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Add Redis Cache
    /// </summary>
    /// <param name="serviceCollection"></param>
    /// <returns></returns>
    public static IServiceCollection AddRedisCache(this IServiceCollection serviceCollection)
    {
        serviceCollection.AddOptions<RedisConfigurationOptions>()
            .BindConfiguration(nameof(RedisConfigurationOptions));
        serviceCollection.AddSingleton<IConnectionMultiplexer>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<RedisConfigurationOptions>>().Value;
            var configuration = new ConfigurationOptions();
            foreach (var host in options.Hosts.Split(",", StringSplitOptions.RemoveEmptyEntries))
            {
                configuration.EndPoints.Add(host);
            }

            return ConnectionMultiplexer.Connect(configuration);
        });
        
        serviceCollection.AddStackExchangeRedisCache(o=>
        {
            o.ConnectionMultiplexerFactory = async () =>
            {
                var sp = serviceCollection.BuildServiceProvider();
                var connection = sp.GetRequiredService<IConnectionMultiplexer>();
                return await Task.FromResult(connection);
            };
        });

        return serviceCollection;
    }
    
    /// <summary>
    /// Add Kafka
    /// </summary>
    /// <param name="serviceCollection"></param>
    /// <returns></returns>
    public static IServiceCollection AddKafka(this IServiceCollection serviceCollection)
    {
        serviceCollection.AddOptions<KafkaConfigurationOptions>()
            .BindConfiguration("Kafka");

        serviceCollection.AddSingleton<IProducer<Null, string>>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<KafkaConfigurationOptions>>().Value;
            var config = new ProducerConfig
            {
                BootstrapServers = options.BootstrapServers
            };

            return new ProducerBuilder<Null, string>(config).Build();
        });
        return serviceCollection;
    }
}
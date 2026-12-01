using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PesePay.Domain;

namespace PesePay;

/// <summary>Registers <see cref="IPesePayClient"/> with dependency injection.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Registers a singleton <see cref="IPesePayClient"/> configured in code.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Sets the keys, environment and result/return URLs.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddPesePay(this IServiceCollection services, Action<PesePayConfiguration> configure)
    {
        var config = new PesePayConfiguration();
        configure(config);

        var client = new PesePayClient(config.IntegrationKey, config.EncryptionKey, config.Environment, config.ResultUrl, config.ReturnUrl);

        services.AddSingleton<IPesePayClient>(client);
        return services;
    }

    /// <summary>
    /// Registers a singleton <see cref="IPesePayClient"/> bound from configuration, such as a
    /// <c>PesePay</c> section of <c>appsettings.json</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The section holding <see cref="PesePayConfiguration"/>'s values.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddPesePay(this IServiceCollection services, IConfiguration configuration)
    {
        var config = new PesePayConfiguration();
        configuration.Bind(config);

        var client = new PesePayClient(config.IntegrationKey, config.EncryptionKey, config.Environment, config.ResultUrl, config.ReturnUrl);

        services.AddSingleton<IPesePayClient>(client);
        return services;
    }
}

using Aspire;
using CommunityToolkit.Aspire.LlamaCpp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Extension methods for registering a llama.cpp client in an <see cref="IHostApplicationBuilder"/>.
/// </summary>
public static class AspireLlamaCppExtensions
{
    private static readonly object s_healthCheckNamesKey = new();

    /// <summary>
    /// The configuration section used for shared and per-connection llama.cpp settings.
    /// </summary>
    internal const string DefaultConfigSectionName = "Aspire:LlamaCpp";

    /// <summary>
    /// Registers a llama.cpp client for the specified connection. Call <see cref="AspireLlamaCppChatClientExtensions.AddChatClient(AspireLlamaCppClientBuilder, string?)"/>
    /// or <see cref="AspireLlamaCppEmbeddingGeneratorExtensions.AddEmbeddingGenerator(AspireLlamaCppClientBuilder, string?)"/> on the returned builder
    /// to register Microsoft.Extensions.AI services.
    /// </summary>
    /// <param name="builder">The <see cref="IHostApplicationBuilder" /> to read config from and add services to.</param>
    /// <param name="connectionName">A name used to retrieve the connection string from the ConnectionStrings configuration section.</param>
    /// <param name="configureSettings">An optional delegate that can be used for customizing options. It's invoked after the settings are read from the configuration.</param>
    /// <returns>An <see cref="AspireLlamaCppClientBuilder"/> that can be used to register AI clients.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no llama.cpp endpoint is provided.</exception>
    public static AspireLlamaCppClientBuilder AddLlamaCppClient(this IHostApplicationBuilder builder, string connectionName, Action<LlamaCppClientSettings>? configureSettings = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionName);

        return AddLlamaCppClientInternal(builder, connectionName, serviceKey: null, configureSettings);
    }

    /// <summary>
    /// Registers a keyed llama.cpp client for the specified connection, using <paramref name="connectionName"/> as the service key.
    /// Call <see cref="AspireLlamaCppChatClientExtensions.AddKeyedChatClient(AspireLlamaCppClientBuilder, string?)"/> or
    /// <see cref="AspireLlamaCppEmbeddingGeneratorExtensions.AddKeyedEmbeddingGenerator(AspireLlamaCppClientBuilder, string?)"/>
    /// on the returned builder to register keyed Microsoft.Extensions.AI services.
    /// </summary>
    /// <param name="builder">The <see cref="IHostApplicationBuilder" /> to read config from and add services to.</param>
    /// <param name="connectionName">A name used to retrieve the connection string from the ConnectionStrings configuration section.</param>
    /// <param name="configureSettings">An optional delegate that can be used for customizing options. It's invoked after the settings are read from the configuration.</param>
    /// <returns>An <see cref="AspireLlamaCppClientBuilder"/> that can be used to register AI clients.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no llama.cpp endpoint is provided.</exception>
    public static AspireLlamaCppClientBuilder AddKeyedLlamaCppClient(this IHostApplicationBuilder builder, string connectionName, Action<LlamaCppClientSettings>? configureSettings = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionName);

        return AddLlamaCppClientInternal(builder, connectionName, serviceKey: connectionName, configureSettings);
    }

    /// <summary>
    /// Registers a keyed llama.cpp client for the specified connection, using the specified <paramref name="serviceKey"/>.
    /// </summary>
    /// <param name="builder">The <see cref="IHostApplicationBuilder" /> to read config from and add services to.</param>
    /// <param name="serviceKey">A unique key that identifies this instance of the llama.cpp client.</param>
    /// <param name="connectionName">A name used to retrieve the connection string from the ConnectionStrings configuration section.</param>
    /// <param name="configureSettings">An optional delegate that can be used for customizing options. It's invoked after the settings are read from the configuration.</param>
    /// <returns>An <see cref="AspireLlamaCppClientBuilder"/> that can be used to register AI clients.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no llama.cpp endpoint is provided.</exception>
    public static AspireLlamaCppClientBuilder AddKeyedLlamaCppClient(this IHostApplicationBuilder builder, object serviceKey, string connectionName, Action<LlamaCppClientSettings>? configureSettings = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(serviceKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionName);

        return AddLlamaCppClientInternal(builder, connectionName, serviceKey, configureSettings);
    }

    private static AspireLlamaCppClientBuilder AddLlamaCppClientInternal(
        IHostApplicationBuilder builder,
        string connectionName,
        object? serviceKey,
        Action<LlamaCppClientSettings>? configureSettings)
    {
        var settings = new LlamaCppClientSettings();
        var configSection = builder.Configuration.GetSection(DefaultConfigSectionName);
        configSection.Bind(settings);
        configSection.GetSection(connectionName).Bind(settings);
        settings.ParseConnectionString(builder.Configuration.GetConnectionString(connectionName));
        configureSettings?.Invoke(settings);

        if (settings.Endpoint is null)
        {
            throw new InvalidOperationException(
                $"A llama.cpp client could not be configured. Ensure valid connection information was provided in 'ConnectionStrings:{connectionName}' or " +
                $"{nameof(LlamaCppClientSettings.Endpoint)} must be provided in the '{DefaultConfigSectionName}:{connectionName}' configuration section.");
        }

        if (!settings.DisableHealthChecks)
        {
            var healthCheckName = GetHealthCheckName(builder, serviceKey);
            var httpClientName = $"{connectionName}_llamacpp_healthcheck";
            var endpoint = settings.Endpoint;

            builder.Services.AddHttpClient(httpClientName);
            builder.TryAddHealthCheck(new HealthCheckRegistration(
                healthCheckName,
                sp => new LlamaCppHealthCheck(sp.GetRequiredService<IHttpClientFactory>().CreateClient(httpClientName), endpoint),
                failureStatus: null,
                tags: null,
                timeout: settings.HealthCheckTimeout > 0 ? TimeSpan.FromMilliseconds(settings.HealthCheckTimeout.Value) : null));
        }

        return new AspireLlamaCppClientBuilder(builder, connectionName, serviceKey, settings);
    }

    private static string GetHealthCheckName(IHostApplicationBuilder builder, object? serviceKey)
    {
        if (serviceKey is null)
        {
            return "LlamaCpp";
        }

        if (!builder.Properties.TryGetValue(s_healthCheckNamesKey, out var value))
        {
            value = new Dictionary<object, string>();
            builder.Properties.Add(s_healthCheckNamesKey, value);
        }

        var names = (Dictionary<object, string>)value;
        if (names.TryGetValue(serviceKey, out var name))
        {
            return name;
        }

        var baseName = $"LlamaCpp_{serviceKey}";
        name = baseName;
        var suffix = 2;
        while (names.Values.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            name = $"{baseName}_{suffix++}";
        }

        names.Add(serviceKey, name);
        return name;
    }
}

using CommunityToolkit.Aspire.LlamaCpp;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenTelemetry;
using System.ClientModel;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Extension methods for registering an <see cref="IChatClient"/> backed by a llama.cpp server.
/// </summary>
public static class AspireLlamaCppChatClientExtensions
{
    internal const string MeaiTelemetrySourceName = "Experimental.Microsoft.Extensions.AI";

    /// <summary>
    /// Registers a singleton <see cref="IChatClient"/> that targets the llama.cpp OpenAI-compatible API.
    /// </summary>
    /// <param name="builder">An <see cref="AspireLlamaCppClientBuilder" />.</param>
    /// <param name="modelId">The model name to use. Defaults to <see cref="LlamaCppClientSettings.Model"/>.</param>
    /// <returns>A <see cref="ChatClientBuilder"/> that can be used to build a pipeline around the inner <see cref="IChatClient"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the chat client is resolved and no model name was provided.</exception>
    public static ChatClientBuilder AddChatClient(this AspireLlamaCppClientBuilder builder, string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        AddTelemetrySource(builder);

        return builder.HostBuilder.Services.AddChatClient(
            services => CreateInnerChatClient(services, builder, modelId));
    }

    /// <summary>
    /// Registers a keyed singleton <see cref="IChatClient"/> that targets the llama.cpp OpenAI-compatible API,
    /// using the service key of the <paramref name="builder"/>.
    /// </summary>
    /// <param name="builder">An <see cref="AspireLlamaCppClientBuilder" /> created by <c>AddKeyedLlamaCppClient</c>.</param>
    /// <param name="modelId">The model name to use. Defaults to <see cref="LlamaCppClientSettings.Model"/>.</param>
    /// <returns>A <see cref="ChatClientBuilder"/> that can be used to build a pipeline around the inner <see cref="IChatClient"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the builder was not created with a service key.</exception>
    public static ChatClientBuilder AddKeyedChatClient(this AspireLlamaCppClientBuilder builder, string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (builder.ServiceKey is null)
        {
            throw new InvalidOperationException(
                $"{nameof(AddKeyedChatClient)} requires a keyed llama.cpp client. Register the client with {nameof(AspireLlamaCppExtensions.AddKeyedLlamaCppClient)}.");
        }

        AddTelemetrySource(builder);

        return builder.HostBuilder.Services.AddKeyedChatClient(
            builder.ServiceKey,
            services => CreateInnerChatClient(services, builder, modelId));
    }

    /// <summary>
    /// Creates the OpenAI-compatible chat client and wraps it in a telemetry client if tracing is enabled.
    /// This doesn't use <c>UseOpenTelemetry()</c> so that the telemetry client stays innermost in the pipeline.
    /// </summary>
    private static IChatClient CreateInnerChatClient(IServiceProvider services, AspireLlamaCppClientBuilder builder, string? modelId)
    {
        var model = ResolveModel(builder, modelId, nameof(AddChatClient));
        IChatClient chatClient = CreateOpenAIClient(builder.Settings).GetChatClient(model).AsIChatClient();

        if (builder.DisableTracing)
        {
            return chatClient;
        }

        var loggerFactory = services.GetService<ILoggerFactory>();
        return new OpenTelemetryChatClient(chatClient, loggerFactory?.CreateLogger(typeof(OpenTelemetryChatClient)), MeaiTelemetrySourceName)
        {
            EnableSensitiveData = builder.Settings.EnableSensitiveTelemetryData,
        };
    }

    internal static string ResolveModel(AspireLlamaCppClientBuilder builder, string? modelId, string methodName) =>
        modelId ?? builder.Settings.Model
            ?? throw new InvalidOperationException(
                $"A llama.cpp model name is required. Provide it with {methodName}(modelId), {nameof(LlamaCppClientSettings)}.{nameof(LlamaCppClientSettings.Model)}, " +
                $"the '{AspireLlamaCppExtensions.DefaultConfigSectionName}:{builder.ConnectionName}:Model' configuration value, or the 'Model' connection string value " +
                "(set automatically when the AppHost references a llama.cpp model resource).");

    internal static OpenAIClient CreateOpenAIClient(LlamaCppClientSettings settings)
    {
        var apiKey = string.IsNullOrEmpty(settings.Key) ? LlamaCppClientSettings.PlaceholderApiKey : settings.Key;
        var endpoint = new Uri($"{settings.Endpoint!.AbsoluteUri.TrimEnd('/')}/v1");

        return new OpenAIClient(new ApiKeyCredential(apiKey), new OpenAIClientOptions { Endpoint = endpoint });
    }

    internal static void AddTelemetrySource(AspireLlamaCppClientBuilder builder)
    {
        if (builder.DisableTracing)
        {
            return;
        }

        builder.HostBuilder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(MeaiTelemetrySourceName));
    }
}

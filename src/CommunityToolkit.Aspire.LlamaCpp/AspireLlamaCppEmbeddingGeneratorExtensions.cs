using CommunityToolkit.Aspire.LlamaCpp;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Extension methods for registering an <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> backed by a llama.cpp server.
/// </summary>
public static class AspireLlamaCppEmbeddingGeneratorExtensions
{
    /// <summary>
    /// Registers a singleton <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> that targets the llama.cpp OpenAI-compatible embeddings API.
    /// </summary>
    /// <param name="builder">An <see cref="AspireLlamaCppClientBuilder" />.</param>
    /// <param name="modelId">The model name to use. Defaults to <see cref="LlamaCppClientSettings.Model"/>.</param>
    /// <returns>An <see cref="EmbeddingGeneratorBuilder{TInput, TEmbedding}"/> that can be used to build a pipeline around the inner generator.</returns>
    /// <remarks>The model must be served for embeddings (<c>AddEmbeddingModel</c> or <c>AsEmbeddingModel</c> in the AppHost).</remarks>
    /// <exception cref="InvalidOperationException">Thrown when the generator is resolved and no model name was provided.</exception>
    public static EmbeddingGeneratorBuilder<string, Embedding<float>> AddEmbeddingGenerator(this AspireLlamaCppClientBuilder builder, string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        AspireLlamaCppChatClientExtensions.AddTelemetrySource(builder);

        return builder.HostBuilder.Services.AddEmbeddingGenerator(
            services => CreateInnerEmbeddingGenerator(services, builder, modelId));
    }

    /// <summary>
    /// Registers a keyed singleton <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> that targets the llama.cpp OpenAI-compatible embeddings API,
    /// using the service key of the <paramref name="builder"/>.
    /// </summary>
    /// <param name="builder">An <see cref="AspireLlamaCppClientBuilder" /> created by <c>AddKeyedLlamaCppClient</c>.</param>
    /// <param name="modelId">The model name to use. Defaults to <see cref="LlamaCppClientSettings.Model"/>.</param>
    /// <returns>An <see cref="EmbeddingGeneratorBuilder{TInput, TEmbedding}"/> that can be used to build a pipeline around the inner generator.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the builder was not created with a service key.</exception>
    public static EmbeddingGeneratorBuilder<string, Embedding<float>> AddKeyedEmbeddingGenerator(this AspireLlamaCppClientBuilder builder, string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (builder.ServiceKey is null)
        {
            throw new InvalidOperationException(
                $"{nameof(AddKeyedEmbeddingGenerator)} requires a keyed llama.cpp client. Register the client with {nameof(AspireLlamaCppExtensions.AddKeyedLlamaCppClient)}.");
        }

        AspireLlamaCppChatClientExtensions.AddTelemetrySource(builder);

        return builder.HostBuilder.Services.AddKeyedEmbeddingGenerator(
            builder.ServiceKey,
            services => CreateInnerEmbeddingGenerator(services, builder, modelId));
    }

    private static IEmbeddingGenerator<string, Embedding<float>> CreateInnerEmbeddingGenerator(IServiceProvider services, AspireLlamaCppClientBuilder builder, string? modelId)
    {
        var model = AspireLlamaCppChatClientExtensions.ResolveModel(builder, modelId, nameof(AddEmbeddingGenerator));
        var generator = AspireLlamaCppChatClientExtensions.CreateOpenAIClient(builder.Settings)
            .GetEmbeddingClient(model)
            .AsIEmbeddingGenerator();

        if (builder.DisableTracing)
        {
            return generator;
        }

        var loggerFactory = services.GetService<ILoggerFactory>();
        return new OpenTelemetryEmbeddingGenerator<string, Embedding<float>>(
            generator,
            loggerFactory?.CreateLogger(typeof(OpenTelemetryEmbeddingGenerator<string, Embedding<float>>)),
            AspireLlamaCppChatClientExtensions.MeaiTelemetrySourceName)
        {
            EnableSensitiveData = builder.Settings.EnableSensitiveTelemetryData,
        };
    }
}

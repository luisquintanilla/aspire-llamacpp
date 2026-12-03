using Aspire.Hosting.ApplicationModel;
using CommunityToolkit.Aspire.Hosting.LlamaCpp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Aspire.Hosting;

public static partial class LlamaCppResourceBuilderExtensions
{
    /// <summary>
    /// Adds a chat or completion model from Hugging Face to the llama.cpp server.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the llama.cpp server.</param>
    /// <param name="hfRepo">The Hugging Face GGUF repository, optionally with a quantization tag, for example <c>bartowski/SmolLM2-135M-Instruct-GGUF:Q4_K_M</c>. The tag defaults to <c>Q4_K_M</c>.</param>
    /// <returns>A builder for the model resource.</returns>
    /// <remarks>
    /// The resource name is generated from the server and repository names (for example <c>llamacpp-SmolLM2-135M-Instruct-GGUF</c>),
    /// and is also the model name clients send. Reference the model from consumers with <c>WithReference(model).WaitFor(model)</c>.
    /// </remarks>
    [AspireExport("addLlamaCppModel", MethodName = "addModel")]
    public static IResourceBuilder<LlamaCppModelResource> AddModel(this IResourceBuilder<ILlamaCppResource> builder, string hfRepo)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(hfRepo);

        return builder.AddModel(GenerateModelResourceName(builder.Resource, hfRepo), hfRepo);
    }

    /// <summary>
    /// Adds a chat or completion model from Hugging Face to the llama.cpp server, with an explicit resource name.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the llama.cpp server.</param>
    /// <param name="name">The name of the model resource. It's also the model name clients send, unless changed with <see cref="WithServedModelName"/>.</param>
    /// <param name="hfRepo">The Hugging Face GGUF repository, optionally with a quantization tag (<c>user/repo[:quant]</c>).</param>
    /// <returns>A builder for the model resource.</returns>
    [AspireExport("addNamedLlamaCppModel", MethodName = "addNamedModel")]
    public static IResourceBuilder<LlamaCppModelResource> AddModel(this IResourceBuilder<ILlamaCppResource> builder, [ResourceName] string name, string hfRepo)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(hfRepo);

        return AddModelCore(builder, name, hfRepo, LlamaCppModelSource.HuggingFace);
    }

    /// <summary>
    /// Adds an embedding model from Hugging Face to the llama.cpp server (served with <c>embeddings = true</c>).
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the llama.cpp server.</param>
    /// <param name="hfRepo">The Hugging Face GGUF repository, optionally with a quantization tag, for example <c>second-state/All-MiniLM-L6-v2-Embedding-GGUF:Q8_0</c>.</param>
    /// <returns>A builder for the model resource.</returns>
    [AspireExport("addLlamaCppEmbeddingModel", MethodName = "addEmbeddingModel")]
    public static IResourceBuilder<LlamaCppModelResource> AddEmbeddingModel(this IResourceBuilder<ILlamaCppResource> builder, string hfRepo)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(hfRepo);

        return builder.AddEmbeddingModel(GenerateModelResourceName(builder.Resource, hfRepo), hfRepo);
    }

    /// <summary>
    /// Adds an embedding model from Hugging Face to the llama.cpp server, with an explicit resource name.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the llama.cpp server.</param>
    /// <param name="name">The name of the model resource. It's also the model name clients send.</param>
    /// <param name="hfRepo">The Hugging Face GGUF repository, optionally with a quantization tag (<c>user/repo[:quant]</c>).</param>
    /// <returns>A builder for the model resource.</returns>
    [AspireExport("addNamedLlamaCppEmbeddingModel", MethodName = "addNamedEmbeddingModel")]
    public static IResourceBuilder<LlamaCppModelResource> AddEmbeddingModel(this IResourceBuilder<ILlamaCppResource> builder, [ResourceName] string name, string hfRepo)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(hfRepo);

        return AddModelCore(builder, name, hfRepo, LlamaCppModelSource.HuggingFace).AsEmbeddingModel();
    }

    /// <summary>
    /// Adds a model from a local GGUF file to the llama.cpp server.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the llama.cpp server.</param>
    /// <param name="name">The name of the model resource. It's also the model name clients send.</param>
    /// <param name="path">The path to the <c>.gguf</c> file on the host. Relative paths are resolved from the AppHost directory.</param>
    /// <returns>A builder for the model resource.</returns>
    /// <remarks>
    /// For the container, the file's directory is bind-mounted read-only at <c>/mnt/models/&lt;name&gt;</c>, so files next to it
    /// (split GGUF parts) are available too. Bind mounts aren't published, so this is intended for local development.
    /// </remarks>
    [AspireExport("addLlamaCppModelFromFile", MethodName = "addModelFromFile")]
    public static IResourceBuilder<LlamaCppModelResource> AddModelFromFile(this IResourceBuilder<ILlamaCppResource> builder, [ResourceName] string name, string path)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fullPath = Path.GetFullPath(path, builder.ApplicationBuilder.AppHostDirectory);
        var modelBuilder = AddModelCore(builder, name, fullPath, LlamaCppModelSource.File);

        if (builder.Resource is LlamaCppResource container)
        {
            var target = $"{LlamaCppResource.HostModelsDirectory}/{name}";
            container.Annotations.Add(new ContainerMountAnnotation(Path.GetDirectoryName(fullPath)!, target, ContainerMountType.BindMount, isReadOnly: true));
            modelBuilder.Resource.ServerModelPath = $"{target}/{Path.GetFileName(fullPath)}";
        }

        return modelBuilder;
    }

    /// <summary>
    /// Adds a model downloaded from a URL to the llama.cpp server (<c>model-url</c>).
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the llama.cpp server.</param>
    /// <param name="name">The name of the model resource. It's also the model name clients send.</param>
    /// <param name="url">The URL of the <c>.gguf</c> file.</param>
    /// <returns>A builder for the model resource.</returns>
    [AspireExport("addLlamaCppModelFromUrl", MethodName = "addModelFromUrl")]
    public static IResourceBuilder<LlamaCppModelResource> AddModelFromUrl(this IResourceBuilder<ILlamaCppResource> builder, [ResourceName] string name, string url)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"The model URL '{url}' must be an absolute http or https URL.", nameof(url));
        }

        return AddModelCore(builder, name, url, LlamaCppModelSource.Url);
    }

    /// <summary>
    /// Serves the model for embeddings (<c>embeddings = true</c>), for models added with <c>AddModelFromFile</c> or <c>AddModelFromUrl</c>.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the model.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    [AspireExport("asLlamaCppEmbeddingModel", MethodName = "asEmbeddingModel")]
    public static IResourceBuilder<LlamaCppModelResource> AsEmbeddingModel(this IResourceBuilder<LlamaCppModelResource> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Resource.IsEmbeddingModel = true;
        return builder;
    }

    /// <summary>
    /// Sets the model name that clients send as the OpenAI <c>model</c> (the preset section name). Defaults to the resource name.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the model.</param>
    /// <param name="servedModelName">The model name exposed by the router.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>The name is included in the model's connection string. Calling this method again replaces the name.</remarks>
    /// <exception cref="DistributedApplicationException">Thrown when another model on the same server already uses the name.</exception>
    [AspireExport("withLlamaCppServedModelName", MethodName = "withServedModelName")]
    public static IResourceBuilder<LlamaCppModelResource> WithServedModelName(this IResourceBuilder<LlamaCppModelResource> builder, string servedModelName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(servedModelName);

        var model = builder.Resource;
        var server = model.Parent;
        LlamaCppPresetWriter.ValidateToken(server.Name, servedModelName, "model name");
        if (LlamaCppResourceExtensions.GetState(server).FindByServedName(servedModelName) is { } existing && !ReferenceEquals(existing, model))
        {
            throw new DistributedApplicationException(
                $"The llama.cpp resource '{server.Name}' already has a model named '{servedModelName}'.");
        }

        model.ServedModelName = servedModelName;
        return builder;
    }

    /// <summary>
    /// Sets the context size for the model (<c>--ctx-size</c>). Defaults to the size the model was trained with.
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the model.</param>
    /// <param name="contextSize">The context size in tokens.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    [AspireExport("withLlamaCppContextSize", MethodName = "withContextSize")]
    public static IResourceBuilder<LlamaCppModelResource> WithContextSize(this IResourceBuilder<LlamaCppModelResource> builder, int contextSize)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(contextSize);

        return builder.WithModelOption("ctx-size", contextSize);
    }

    /// <summary>
    /// Sets a llama-server option for this model (a key in the model's section of the models preset).
    /// </summary>
    /// <param name="builder">The <see cref="IResourceBuilder{T}"/> for the model.</param>
    /// <param name="key">A <c>llama-server</c> argument name without leading dashes (for example <c>n-gpu-layers</c>, <c>pooling</c> or <c>chat-template</c>), a short form, or an <c>LLAMA_ARG_*</c> name.</param>
    /// <param name="value">The value. Booleans are written as <c>true</c>/<c>false</c>.</param>
    /// <returns>A reference to the <see cref="IResourceBuilder{T}"/>.</returns>
    /// <remarks>Calling this method again with the same key replaces the value.</remarks>
    [AspireExport("withLlamaCppModelOption", MethodName = "withModelOption")]
    public static IResourceBuilder<LlamaCppModelResource> WithModelOption(this IResourceBuilder<LlamaCppModelResource> builder, string key, object value)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        builder.Resource.Options[key] = LlamaCppPresetWriter.FormatValue(value);
        return builder;
    }

    private static IResourceBuilder<LlamaCppModelResource> AddModelCore(IResourceBuilder<ILlamaCppResource> builder, string name, string model, LlamaCppModelSource source)
    {
        var state = LlamaCppResourceExtensions.GetState(builder.Resource);
        LlamaCppPresetWriter.ValidateToken(builder.Resource.Name, name, "model name");
        if (state.FindByServedName(name) is not null)
        {
            throw new DistributedApplicationException(
                $"The llama.cpp resource '{builder.Resource.Name}' already has a model named '{name}'.");
        }

        var modelResource = new LlamaCppModelResource(name, model, source, builder.Resource);
        state.Models.Add(modelResource);

        // Aspire only propagates parent state to child resources of containers, so mirror it for the local executable.
        if (builder.Resource is LlamaCppExecutableResource)
        {
            builder.ApplicationBuilder.Eventing.Subscribe<InitializeResourceEvent>(modelResource, (@event, cancellationToken) =>
            {
                var stopping = @event.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
                _ = MirrorParentStateAsync(modelResource, @event.Notifications, stopping);
                return Task.CompletedTask;
            });
        }

        var healthCheckKey = $"{name}_llamacpp_model_check";
        builder.ApplicationBuilder.Services.AddHealthChecks()
            .Add(new HealthCheckRegistration(healthCheckKey, _ => new LlamaCppModelHealthCheck(modelResource), failureStatus: default, tags: default));

        return builder.ApplicationBuilder.AddResource(modelResource)
            .WithIconName("BrainCircuit")
            .WithHealthCheck(healthCheckKey)
            .WithModelCommand("load-model", "Load model", "Load the model into the llama.cpp router.", "ArrowUpload", LlamaCppRouterClient.LoadAsync)
            .WithModelCommand("unload-model", "Unload model", "Unload the model to free memory. It's loaded again on the next request.", "ArrowDownload", LlamaCppRouterClient.UnloadAsync);
    }

    private static async Task MirrorParentStateAsync(LlamaCppModelResource model, ResourceNotificationService notifications, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var update in notifications.WatchAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!ReferenceEquals(update.Resource, model.Parent))
                {
                    continue;
                }

                var parent = update.Snapshot;
                await notifications.PublishUpdateAsync(model, s => s with
                {
                    State = parent.State,
                    StartTimeStamp = parent.StartTimeStamp,
                    StopTimeStamp = parent.StopTimeStamp,
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static IResourceBuilder<LlamaCppModelResource> WithModelCommand(
        this IResourceBuilder<LlamaCppModelResource> builder,
        string name,
        string displayName,
        string description,
        string iconName,
        Func<LlamaCppModelResource, CancellationToken, Task<HttpResponseMessage>> send)
    {
        var model = builder.Resource;
        return builder.WithCommand(
            name,
            displayName,
            async context =>
            {
                try
                {
                    using var response = await send(model, context.CancellationToken).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        return CommandResults.Success();
                    }

                    var body = await response.Content.ReadAsStringAsync(context.CancellationToken).ConfigureAwait(false);
                    return CommandResults.Failure($"llama.cpp returned {(int)response.StatusCode}: {body}");
                }
                catch (HttpRequestException ex)
                {
                    return CommandResults.Failure(ex);
                }
            },
            new CommandOptions
            {
                Description = description,
                IconName = iconName,
                IconVariant = IconVariant.Regular,
                UpdateState = context => context.ResourceSnapshot.State?.Text == KnownResourceStates.Running
                    ? ResourceCommandState.Enabled
                    : ResourceCommandState.Disabled,
            });
    }

    private static string GenerateModelResourceName(ILlamaCppResource server, string hfRepo)
    {
        var modelName = hfRepo.TrimEnd('/', '\\').Split('/', '\\').Last().Split(':')[0];
        var sanitizedName = string.Concat(modelName.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '-')).Trim('-');
        return $"{server.Name}-{(sanitizedName.Length == 0 ? "model" : sanitizedName)}";
    }
}
